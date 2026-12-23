param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out = Join-Path $root ("bin\" + $Configuration + "\net10.0-windows10.0.26100.0\win-x64")
$dist = Join-Path $root "dist\minecraft"
$zip = Join-Path $root "dist\lyra-ext-minecraft.zip"

Push-Location $root
try {
    & dotnet build LyraMinecraft.csproj -c $Configuration --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
} finally { Pop-Location }

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist -Force | Out-Null
Copy-Item (Join-Path $out "*") $dist -Recurse -Force
# 清掉 SDK 偶尔产生的嵌套同名目录，保证 zip 根目录就是扩展清单和 DLL。
$nested = Join-Path $dist "LyraMinecraft"
if (Test-Path $nested) { Remove-Item $nested -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $dist "*") -DestinationPath $zip -CompressionLevel Optimal
Write-Host ("built " + $zip)
