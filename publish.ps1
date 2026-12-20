param(
    [string]$Runtime = "win-x64",
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"

Write-Host "Shortcut tek dosya (.exe) olarak derleniyor ($Runtime)..." -ForegroundColor Cyan

if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}

dotnet publish Shortcut.csproj `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:PublishSingleFile=true `
    -p:IncludeAllContentForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Get-ChildItem -Path $OutputDir -Filter "*.xml" -ErrorAction SilentlyContinue | Remove-Item -Force

$exePath = Join-Path $OutputDir "Shortcut.exe"
$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 1)
Write-Host "Hazır: $exePath ($sizeMb MB)" -ForegroundColor Green
