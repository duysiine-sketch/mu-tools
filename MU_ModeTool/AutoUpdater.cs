
private static void StartReplacementScript(string downloadUrl, string exePath)
{
    static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    var scriptPath = Path.Combine(
        Path.GetTempPath(),
        "mu-tools-update-" + Guid.NewGuid().ToString("N") + ".ps1");

    var exeName = Path.GetFileName(exePath);

    var script = $@"
$ErrorActionPreference = 'Stop'
$processIdToWait = {Environment.ProcessId}
$downloadUrl = {PsQuote(downloadUrl)}
$targetExe = {PsQuote(exePath)}
$exeName = {PsQuote(exeName)}
$work = Join-Path $env:TEMP ('MU-Tools-update-' + [guid]::NewGuid().ToString('N'))

try {{
    while (Get-Process -Id $processIdToWait -ErrorAction SilentlyContinue) {{
        Start-Sleep -Milliseconds 400
    }}

    New-Item -ItemType Directory -Path $work -Force | Out-Null
    $zip = Join-Path $work 'update.zip'
    Invoke-WebRequest -Uri $downloadUrl -OutFile $zip
    Expand-Archive -LiteralPath $zip -DestinationPath $work -Force

    $newExe = Get-ChildItem -LiteralPath $work -Filter $exeName -File -Recurse |
        Select-Object -First 1

    if (-not $newExe) {{ throw ""Package does not contain $exeName"" }}

    Copy-Item -LiteralPath $newExe.FullName -Destination $targetExe -Force
    Start-Process -FilePath $targetExe
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
}}
catch {{
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show(""Không thể tự cập nhật MU-Tools:`n$($_.Exception.Message)`nHãy tải bản mới thủ công từ GitHub."", 'MU-Tools Update') | Out-Null
}}
";

    File.WriteAllText(scriptPath, script, new UTF8Encoding(false));

    Process.Start(new ProcessStartInfo
    {
        FileName = "powershell.exe",
        Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + QuoteArg(scriptPath),
        UseShellExecute = false,
        CreateNoWindow = true
    });
}
