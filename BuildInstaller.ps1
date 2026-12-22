# ============================================================================
#  Builds DIslandSetup.exe - standalone Material You installer for D|Island.
#  Embeds compressed DynamicIsland.exe + Material You pill icon (DIsland.ico).
#
#  Usage:
#     powershell -ExecutionPolicy Bypass -File BuildInstaller.ps1
# ============================================================================
[CmdletBinding()]
param(
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-Compiler {
    $candidates = @(
        "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
        "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    )
    foreach ($c in $candidates) { if (Test-Path -LiteralPath $c) { return $c } }
    throw "csc.exe not found. Install the .NET Framework 4.x."
}

$exePath = Join-Path $root 'DynamicIsland.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    Write-Host "DynamicIsland.exe not found - running Build.ps1 first..." -ForegroundColor Cyan
    & (Join-Path $root 'Build.ps1')
}
if (-not (Test-Path -LiteralPath $exePath)) { throw "Build.ps1 did not produce DynamicIsland.exe" }

$icoPath = Join-Path $root 'assets\DIsland.ico'
if (-not (Test-Path -LiteralPath $icoPath)) { throw "missing icon: $icoPath" }

$installerSrc = Join-Path $root 'Installer.cs'
if (-not (Test-Path -LiteralPath $installerSrc)) { throw "missing source: $installerSrc" }

$outDir = Join-Path $root 'release'
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
if (-not $OutputPath) { $OutputPath = Join-Path $outDir 'DIslandSetup.exe' }

# Compress DynamicIsland.exe into a temporary .gz payload resource
$tmpGz = Join-Path $env:TEMP ("DIsland_Payload_" + [Guid]::NewGuid().ToString("N") + ".gz")
try {
    $inStream = [System.IO.File]::OpenRead($exePath)
    try {
        $outStream = [System.IO.File]::Create($tmpGz)
        try {
            $gz = New-Object System.IO.Compression.GZipStream($outStream, [System.IO.Compression.CompressionLevel]::Optimal)
            try { $inStream.CopyTo($gz) } finally { $gz.Dispose() }
        } finally { $outStream.Dispose() }
    } finally { $inStream.Dispose() }

    $csc = Find-Compiler
    $cscArgs = @(
        '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:4',
        "/win32icon:$icoPath",
        "/resource:$tmpGz,DIsland.Payload.gz",
        "/resource:$icoPath,DIsland.AppIcon.ico",
        '/reference:System.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll',
        "/out:$OutputPath",
        $installerSrc
    )

    Write-Host "building installer : $OutputPath" -ForegroundColor Cyan
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "installer compilation failed with exit code $LASTEXITCODE" }

    $size = [math]::Round((Get-Item -LiteralPath $OutputPath).Length / 1KB, 1)
    Write-Host "OK - built $OutputPath ($size KB)" -ForegroundColor Green
}
finally {
    if (Test-Path -LiteralPath $tmpGz) { Remove-Item -LiteralPath $tmpGz -Force -ErrorAction SilentlyContinue }
}
