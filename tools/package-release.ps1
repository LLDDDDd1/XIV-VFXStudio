param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot "Directory.Build.props"
if (-not $Version) {
    [xml]$props = Get-Content $propsPath
    $Version = $props.Project.PropertyGroup.VersionPrefix
    if (-not $Version) { $Version = "0.3.3" }
}
if (-not $OutDir) { $OutDir = Join-Path $repoRoot "dist" }

$pkgName = "XIV-VFXStudio-v$Version-win-x64"
$stageRoot = Join-Path $env:TEMP "vfxstudio-pkg-$Version"
$pkgDir = Join-Path $stageRoot $pkgName
$appDir = Join-Path $pkgDir "app"
$runtimeDir = Join-Path $pkgDir "runtime"

Write-Host "=== Packaging $pkgName ($Configuration) ===" -ForegroundColor Cyan
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
New-Item -ItemType Directory -Path $appDir, $runtimeDir | Out-Null

# 1. Build GUI & CLI with unified version
$guiOut = Join-Path $stageRoot "build-gui"
$cliOut = Join-Path $stageRoot "build-cli"

Write-Host "[1/6] Building GUI (XIV-VFXStudio)..."
dotnet build (Join-Path $repoRoot "src\VfxEditor.App\VfxEditor.App.csproj") `
    -c $Configuration -p:Platform=x64 -p:VersionPrefix=$Version `
    -o $guiOut --nologo
if ($LASTEXITCODE -ne 0) { throw "GUI build failed" }

Write-Host "[2/6] Building CLI (vfx)..."
dotnet build (Join-Path $repoRoot "src\VfxEditor.Cli\VfxEditor.Cli.csproj") `
    -c $Configuration -p:Platform=x64 -p:VersionPrefix=$Version `
    -o $cliOut --nologo
if ($LASTEXITCODE -ne 0) { throw "CLI build failed" }

# 2. Merge GUI + CLI into single shared app/ folder (zero duplicate DLLs)
Write-Host "[3/6] Merging GUI and CLI into shared app/ directory..."
Copy-Item -Path (Join-Path $guiOut "*") -Destination $appDir -Recurse -Force
Get-ChildItem -Path $cliOut -Force | ForEach-Object {
    $dest = Join-Path $appDir $_.Name
    if ($_.Name -like "vfx.*" -or -not (Test-Path $dest)) {
        Copy-Item -Path $_.FullName -Destination $dest -Recurse -Force
    }
}
# Strip .pdb in Release packages and prune non-win-x64 native runtimes to keep archive lean
if ($Configuration -ieq "Release") {
    Get-ChildItem -Path $appDir -Filter "*.pdb" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
}
$appRuntimes = Join-Path $appDir "runtimes"
if (Test-Path $appRuntimes) {
    Get-ChildItem -Path $appRuntimes -Directory | Where-Object { $_.Name -notin @("win-x64", "win") } | Remove-Item -Recurse -Force
}

# 3. Copy isolated .NET 10 Microsoft.NETCore.App runtime (shared by both GUI and CLI)
Write-Host "[4/6] Bundling isolated .NET 10 runtime..."
$candidates = @(
    $env:DOTNET_ROOT,
    (Split-Path -Parent (Get-Command dotnet).Source),
    "C:\Program Files\dotnet"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

$dotnetRoot = $null
$fxrVer = $null
$rtVer = $null
foreach ($cand in $candidates) {
    $fxrDir = Join-Path $cand "host\fxr"
    $ncDir = Join-Path $cand "shared\Microsoft.NETCore.App"
    if ((Test-Path $fxrDir) -and (Test-Path $ncDir)) {
        $f = (Get-ChildItem $fxrDir -Directory | Where-Object { $_.Name -like "10.*" } | Sort-Object Name -Descending | Select-Object -First 1).Name
        $r = (Get-ChildItem $ncDir -Directory | Where-Object { $_.Name -like "10.*" } | Sort-Object Name -Descending | Select-Object -First 1).Name
        if ($f -and $r) {
            $dotnetRoot = $cand
            $fxrVer = $f
            $rtVer = $r
            break
        }
    }
}
if (-not $dotnetRoot) { throw "Could not find installed .NET 10 runtime in: $($candidates -join ', ')" }
$hostFxrBase = Join-Path $dotnetRoot "host\fxr"
$netCoreBase = Join-Path $dotnetRoot "shared\Microsoft.NETCore.App"
Write-Host "  Using .NET runtime $rtVer (fxr $fxrVer) from $dotnetRoot"

New-Item -ItemType Directory -Path (Join-Path $runtimeDir "host\fxr\$fxrVer"), (Join-Path $runtimeDir "shared\Microsoft.NETCore.App\$rtVer") -Force | Out-Null
Copy-Item -Path (Join-Path $hostFxrBase "$fxrVer\*") -Destination (Join-Path $runtimeDir "host\fxr\$fxrVer") -Recurse -Force
Copy-Item -Path (Join-Path $netCoreBase "$rtVer\*") -Destination (Join-Path $runtimeDir "shared\Microsoft.NETCore.App\$rtVer") -Recurse -Force

# 4. Compile tiny root launchers for GUI (WinExe) and CLI (Console, stdio-preserving for MCP)
Write-Host "[5/6] Building root launchers (XIV-VFXStudio.exe & vfx.exe)..."
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }
$iconPath = Join-Path $repoRoot "src\VfxEditor.App\Assets\app.ico"

$guiShimSrc = Join-Path $stageRoot "GuiLauncher.cs"
@'
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
static class Launcher {
    static string Quote(string a) {
        if (a.Length == 0) return "\"\"";
        if (a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        var sb = new StringBuilder("\"");
        int bs = 0;
        foreach (char c in a) {
            if (c == '\\') bs++;
            else if (c == '"') { sb.Append('\\', bs * 2 + 1).Append('"'); bs = 0; }
            else { sb.Append('\\', bs).Append(c); bs = 0; }
        }
        sb.Append('\\', bs * 2).Append('"');
        return sb.ToString();
    }
    [STAThread]
    static void Main(string[] args) {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string target = Path.Combine(root, "app", "XIV-VFXStudio.exe");
        var psi = new ProcessStartInfo(target) {
            UseShellExecute = false,
            WorkingDirectory = root,
            Arguments = string.Join(" ", Array.ConvertAll(args, Quote))
        };
        psi.EnvironmentVariables["DOTNET_ROOT"] = Path.Combine(root, "runtime");
        psi.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        Process.Start(psi);
    }
}
'@ | Set-Content -Path $guiShimSrc -Encoding UTF8

$cliShimSrc = Join-Path $stageRoot "CliLauncher.cs"
@'
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
static class CliLauncher {
    static string Quote(string a) {
        if (a.Length == 0) return "\"\"";
        if (a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        var sb = new StringBuilder("\"");
        int bs = 0;
        foreach (char c in a) {
            if (c == '\\') bs++;
            else if (c == '"') { sb.Append('\\', bs * 2 + 1).Append('"'); bs = 0; }
            else { sb.Append('\\', bs).Append(c); bs = 0; }
        }
        sb.Append('\\', bs * 2).Append('"');
        return sb.ToString();
    }
    static int Main(string[] args) {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string target = Path.Combine(root, "app", "vfx.exe");
        var psi = new ProcessStartInfo(target) {
            UseShellExecute = false,
            Arguments = string.Join(" ", Array.ConvertAll(args, Quote))
        };
        psi.EnvironmentVariables["DOTNET_ROOT"] = Path.Combine(root, "runtime");
        psi.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        using (var proc = Process.Start(psi)) {
            proc.WaitForExit();
            return proc.ExitCode;
        }
    }
}
'@ | Set-Content -Path $cliShimSrc -Encoding UTF8

$guiExe = Join-Path $pkgDir "XIV-VFXStudio.exe"
$cliExe = Join-Path $pkgDir "vfx.exe"
& $csc /nologo /optimize+ /target:winexe /platform:x64 "/win32icon:$iconPath" "/out:$guiExe" $guiShimSrc
if ($LASTEXITCODE -ne 0) { throw "GUI launcher compilation failed" }
& $csc /nologo /optimize+ /target:exe /platform:x64 "/win32icon:$iconPath" "/out:$cliExe" $cliShimSrc
if ($LASTEXITCODE -ne 0) { throw "CLI launcher compilation failed" }

# 5. Copy docs, license, examples, and plugins
Copy-Item -Path (Join-Path $repoRoot "LICENSE"), (Join-Path $repoRoot "README.md"), (Join-Path $repoRoot "mcp-config.example.json") -Destination $pkgDir -Force
if (Test-Path (Join-Path $repoRoot "examples")) {
    Copy-Item -Path (Join-Path $repoRoot "examples") -Destination (Join-Path $pkgDir "examples") -Recurse -Force
}
$pluginsDir = Join-Path $pkgDir "plugins"
New-Item -ItemType Directory -Path $pluginsDir -Force | Out-Null
foreach ($f in @("ffxiv_vfx.zip", "VfxStudio.zip", "README.md")) {
    $src = Join-Path $repoRoot "dist\$f"
    if (Test-Path $src) { Copy-Item -Path $src -Destination $pluginsDir -Force }
}

# 6. Create zip + .sha256 for GitHub Releases
Write-Host "[6/6] Compressing release archive & generating SHA-256..."
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$zipPath = Join-Path $OutDir "$pkgName.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path $pkgDir -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $pkgName.zip" | Set-Content -Path "$zipPath.sha256" -Encoding ASCII

$sizeMB = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host ""
Write-Host "Done! Unified GUI + CLI release created:" -ForegroundColor Green
Write-Host "  Archive : $zipPath ($sizeMB MB)"
Write-Host "  SHA-256 : $zipPath.sha256 ($hash)"
Write-Host "  Layout  : XIV-VFXStudio.exe + vfx.exe + app/ + runtime/ + examples/ + plugins/"
