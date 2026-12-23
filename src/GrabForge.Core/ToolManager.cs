using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrabForge.Core;

public sealed record ToolDefinition(string Id, string Repository, string AssetName, string[] Executables, string LicenseUrl, Regex? AlternateAssetName = null);
public sealed record ToolRelease(string Version, Uri DownloadUrl, string Sha256);
public sealed record ToolInstallation(string Version, string Sha256, DateTimeOffset InstalledAt, string Source, string? ExecutableVersion = null);
public sealed class ToolManager(PortableStore store, HttpClient http)
{
    public static readonly ToolDefinition[] Definitions = [
        new("yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", ["yt-dlp.exe"], "https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE"),
        new("ffmpeg", "FFmpeg-Builds/FFmpeg-Builds", "ffmpeg-master-latest-win64-gpl.zip", ["ffmpeg.exe", "ffprobe.exe"],
            "https://github.com/FFmpeg-Builds/FFmpeg-Builds",
            new Regex(@"\Affmpeg-N-[0-9]+-g[0-9a-f]+-win64-gpl\.zip\z", RegexOptions.CultureInvariant)),
        new("deno", "denoland/deno", "deno-x86_64-pc-windows-msvc.zip", ["deno.exe"], "https://github.com/denoland/deno/blob/main/LICENSE.md")
    ];
    private readonly SemaphoreSlim mutation = new(1);
    private int activeUsers;
    public ToolPaths Paths => new(Path.Combine(store.Tools, "yt-dlp", "yt-dlp.exe"), Path.Combine(store.Tools, "ffmpeg", "ffmpeg.exe"), Path.Combine(store.Tools, "ffmpeg", "ffprobe.exe"), Path.Combine(store.Tools, "deno", "deno.exe"));
    public IDisposable AcquireUsage()
    {
        lock (mutation) { if (mutation.CurrentCount == 0) throw new InvalidOperationException("ツール更新中です。完了後に操作してください。"); activeUsers++; }
        return new Usage(() => { lock (mutation) activeUsers--; });
    }
    private sealed class Usage(Action dispose) : IDisposable { private int disposed; public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) dispose(); } }
    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"GrabForge/{AppUpdates.CurrentVersion} (+https://github.com/itan2929/GrabForge)");
        return client;
    }
    public ToolInstallation? Installed(string id)
    {
        var manifest = Path.Combine(store.Tools, id, "installation.json");
        return File.Exists(manifest) ? JsonSerializer.Deserialize<ToolInstallation>(File.ReadAllText(manifest), Json.Options) : null;
    }
    public async Task<ToolRelease> LatestAsync(ToolDefinition tool, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"https://api.github.com/repos/{tool.Repository}/releases/latest", ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{tool.Id}: 配布情報を取得できませんでした (HTTP {(int)response.StatusCode})。", null, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var release = json.RootElement;
        var version = release.GetProperty("tag_name").GetString() ?? "unknown";
        var assets = release.GetProperty("assets").EnumerateArray().ToArray();
        var candidates = assets.Where(a => a.GetProperty("name").GetString() == tool.AssetName).ToArray();
        if (candidates.Length == 0 && tool.AlternateAssetName is { } alternate)
            candidates = assets.Where(a => a.GetProperty("name").GetString() is { } name && alternate.IsMatch(name)).ToArray();
        if (candidates.Length == 0)
            throw new IOException($"{tool.Id} {version}: 対応する Windows x64 配布ファイルがありません。");
        if (candidates.Length > 1)
            throw new IOException($"{tool.Id} {version}: 対応する配布ファイルが複数あり、特定できません。");

        var asset = candidates[0];
        var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || !IsSha256(digest[7..]))
            throw new IOException($"{tool.Id} {version}: 配布ファイルの SHA-256 を取得できません。");
        var url = asset.GetProperty("browser_download_url").GetString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new IOException($"{tool.Id} {version}: 配布ファイルの HTTPS URL が不正です。");

        return new ToolRelease(version, uri, digest[7..]);
    }
    public async Task InstallAsync(ToolDefinition tool, Action<string> progress, CancellationToken ct = default)
    {
        lock (mutation) { if (activeUsers > 0 || !mutation.Wait(0)) throw new InvalidOperationException("解析・ダウンロード・更新中はツールを変更できません。"); }
        var staging = Path.Combine(store.Tools, ".staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging); var release = await LatestAsync(tool, ct);
            progress($"{tool.Id}: ダウンロード中…"); var archive = Path.Combine(staging, tool.AssetName);
            await DownloadVerifiedAsync(http, release.DownloadUrl, archive, release.Sha256, progress, ct);
            var content = Path.Combine(staging, "content"); Directory.CreateDirectory(content);
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(archive);
                foreach (var name in tool.Executables)
                {
                    var entries = zip.Entries.Where(e => Path.GetFileName(e.FullName).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (entries.Length != 1)
                        throw new InvalidDataException($"{tool.Id} {release.Version}: ZIP 内の {name} を特定できません。");
                    var entry = entries[0];
                    await using var source = entry.Open(); await using var target = File.Create(Path.Combine(content, name)); await source.CopyToAsync(target, ct);
                }
                foreach (var entry in zip.Entries.Where(e => e.Length > 0 && (e.FullName.Contains("LICENSE", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("COPYING", StringComparison.OrdinalIgnoreCase))))
                { var name = "license-" + Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(entry.FullName); entry.ExtractToFile(Path.Combine(content, name)); }
            }
            else File.Copy(archive, Path.Combine(content, tool.Executables[0]));
            string? executableVersion = null;
            foreach (var name in tool.Executables)
            {
                progress($"{name}: 動作確認中…");
                var args = name.StartsWith("ff") ? new[] { "-version" } : new[] { "--version" };
                using var check = CancellationTokenSource.CreateLinkedTokenSource(ct); check.CancelAfter(TimeSpan.FromSeconds(20));
                var probe = await new ToolProcess().RunAsync(Path.Combine(content, name), args, cancellationToken: check.Token);
                ToolProcess.RequireSuccess(probe); executableVersion ??= probe.Output.Split('\n')[0].Trim();
            }
            await File.WriteAllTextAsync(Path.Combine(content, "SOURCE.txt"), $"Source: {release.DownloadUrl}\nLicense: {tool.LicenseUrl}\nSHA-256: {release.Sha256}\n", ct);
            var installation = new ToolInstallation(release.Version, release.Sha256, DateTimeOffset.UtcNow, release.DownloadUrl.AbsoluteUri, executableVersion);
            await File.WriteAllTextAsync(Path.Combine(content, "installation.json"), JsonSerializer.Serialize(installation, Json.Options), ct);
            ct.ThrowIfCancellationRequested(); var current = Path.Combine(store.Tools, tool.Id); var backup = current + ".previous";
            if (Directory.Exists(backup)) await WindowsFileOperations.RetryAsync(() => Directory.Delete(backup, true), ct);
            if (Directory.Exists(current)) await WindowsFileOperations.RetryAsync(() => Directory.Move(current, backup), ct);
            try { await WindowsFileOperations.RetryAsync(() => Directory.Move(content, current), ct); }
            catch { if (Directory.Exists(backup) && !Directory.Exists(current)) await WindowsFileOperations.RetryAsync(() => Directory.Move(backup, current)); throw; }
            progress($"{tool.Id}: {release.Version} を準備しました。");
        }
        finally
        {
            try { if (Directory.Exists(staging)) await WindowsFileOperations.RetryAsync(() => Directory.Delete(staging, true)); }
            finally { mutation.Release(); }
        }
    }
    public static async Task DownloadVerifiedAsync(HttpClient http, Uri source, string destination, string expectedSha256, Action<string>? progress, CancellationToken ct)
    {
        if (!IsSha256(expectedSha256)) throw new InvalidDataException("SHA-256が不正です。");
        if (source.Scheme != "https") throw new InvalidDataException("HTTPS以外の配布元は使用できません。");
        using var response = await http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, ct); response.EnsureSuccessStatusCode();
        await using (var input = await response.Content.ReadAsStreamAsync(ct))
        await using (var output = File.Create(destination))
        {
            var buffer = new byte[131072]; long total = 0; long next = 8 * 1024 * 1024;
            int n; while ((n = await input.ReadAsync(buffer, ct)) > 0)
            {
                total += n; if (total > 2L * 1024 * 1024 * 1024) throw new IOException("配布物がサイズ上限を超えました。");
                await output.WriteAsync(buffer.AsMemory(0, n), ct);
                if (total >= next) { progress?.Invoke($"受信 {total / 1048576} MB"); next = total + 8 * 1024 * 1024; }
            }
            if (response.Content.Headers.ContentLength is long length && total != length) throw new IOException("ダウンロードが不完全です。");
        }
        await using var file = File.OpenRead(destination); var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("SHA-256が一致しません。インストールを中止しました。");
    }
    public static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
}
