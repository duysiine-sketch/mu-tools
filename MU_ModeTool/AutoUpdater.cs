
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MU_ModeTool;

internal static class AutoUpdater
{
    private const string LatestReleaseApi =
        "https://api.github.com/repos/duysiine-sketch/mu-tools/releases/latest";

    private const string PackageAssetName = "MU-Tools-win-x86.zip";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12)
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("MU-Tools-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        return client;
    }

    // Returns true only when an update has been handed off and this process exits.
    public static async Task<bool> CheckAndInstallAsync()
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApi);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return false;

            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();

            var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(stream);

            if (release is null ||
                !Version.TryParse(
                    (release.TagName ?? "").TrimStart('v', 'V'),
                    out var latest))
            {
                return false;
            }

            var current = Assembly.GetExecutingAssembly().GetName().Version
                          ?? new Version(1, 0, 0);

            if (latest <= current)
                return false;

            var asset = release.Assets?.FirstOrDefault(a =>
                string.Equals(
                    a.Name,
                    PackageAssetName,
                    StringComparison.OrdinalIgnoreCase));

            if (asset?.BrowserDownloadUrl is null ||
                !Uri.TryCreate(
                    asset.BrowserDownloadUrl,
                    UriKind.Absolute,
                    out var assetUri) ||
                assetUri.Host != "github.com")
            {
                MessageBox.Show(
                    "Có phiên bản mới nhưng GitHub Release chưa có file " +
                    PackageAssetName + ".",
                    "MU-Tools Update",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                return false;
            }

            var exePath = Environment.ProcessPath;

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return false;

            var answer = MessageBox.Show(
                $"Đã có phiên bản MU-Tools mới: {latest}\n" +
                $"Phiên bản hiện tại: {current}\n\n" +
                "Tool sẽ tự tải bản mới, thay thế và mở lại. Tiếp tục?",
                "MU-Tools Update",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (answer != DialogResult.Yes)
                return false;

            StartReplacementScript(asset.BrowserDownloadUrl, exePath);

            Environment.Exit(0);
            return true;
        }
        catch (Exception ex)
        {
            // An update check must never prevent the licensed tool from opening.
            Debug.WriteLine("Auto-update check failed: " + ex);
            return false;
        }
    }

    private static void StartReplacementScript(string downloadUrl, string exePath)
    {
        static string PsQuote(string value)
        {
            return "'" + value.Replace("'", "''") + "'";
        }

        var scriptPath = Path.Combine(
            Path.GetTempPath(),
            "mu-tools-update-" + Guid.NewGuid().ToString("N") + ".ps1");

        var exeName = Path.GetFileName(exePath);

        var script = $$"""
$ErrorActionPreference = 'Stop'
$processIdToWait = {{Environment.ProcessId}}
$downloadUrl = {{PsQuote(downloadUrl)}}
$targetExe = {{PsQuote(exePath)}}
$exeName = {{PsQuote(exeName)}}
$work = Join-Path $env:TEMP ('MU-Tools-update-' + [guid]::NewGuid().ToString('N'))

try {
    while (Get-Process -Id $processIdToWait -ErrorAction SilentlyContinue) {
        Start-Sleep -Milliseconds 400
    }

    New-Item -ItemType Directory -Path $work -Force | Out-Null

    $zip = Join-Path $work 'update.zip'

    Invoke-WebRequest -Uri $downloadUrl -OutFile $zip
    Expand-Archive -LiteralPath $zip -DestinationPath $work -Force

    $newExe = Get-ChildItem -LiteralPath $work -Filter $exeName -File -Recurse |
        Select-Object -First 1

    if (-not $newExe) {
        throw "Package does not contain $exeName"
    }

    Copy-Item -LiteralPath $newExe.FullName -Destination $targetExe -Force

    Start-Process -FilePath $targetExe

    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue

    Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
}
catch {
    Add-Type -AssemblyName PresentationFramework

    [System.Windows.MessageBox]::Show(
        "Không thể tự cập nhật MU-Tools:`n$($_.Exception.Message)`nHãy tải bản mới thủ công từ GitHub.",
        'MU-Tools Update'
    ) | Out-Null
}
""";

        File.WriteAllText(
            scriptPath,
            script,
            new UTF8Encoding(false));

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " +
                        QuoteArg(scriptPath),
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static string QuoteArg(string value)
    {
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }

    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAsset>? Assets { get; set; }
    }

    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }
}
