<#
.SYNOPSIS
    Script biên dịch & cập nhật trực tiếp đúng 1 file chính TaiAiAddin.dll duy nhất vào 1 Bundle duy nhất.
.DESCRIPTION
    1. Biên dịch 1 lần duy nhất (Release|x64) ra TaiAiAddin\bin\x64\Release\TaiAiAddin.dll.
    2. Safe-Copy trực tiếp vào 1 bundle duy nhất:
       %APPDATA%\Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\TaiAiAddin.dll
    3. Tự động dọn sạch các file .old đã nhả khóa & không tạo bất kỳ file TaiAiAddin_Hot_* nào.
#>
param(
    [string]$Configuration = "Release",
    [string]$Platform = "x64"
)

$ErrorActionPreference = "Stop"

# 1. Tìm thư mục gốc dự án
$dir = $PSScriptRoot
while ($dir -and -not (Test-Path (Join-Path $dir "TaiAiAddin\TaiAiAddin.csproj"))) {
    $parent = Split-Path -Parent $dir
    if ($parent -eq $dir) { break }
    $dir = $parent
}
$projectRoot = $dir

if (-not $projectRoot -or -not (Test-Path (Join-Path $projectRoot "TaiAiAddin\TaiAiAddin.csproj"))) {
    Write-Error "Không tìm thấy thư mục dự án chứa TaiAiAddin\TaiAiAddin.csproj!"
    exit 1
}

$csprojPath = Join-Path $projectRoot "TaiAiAddin\TaiAiAddin.csproj"
$msBuildExe = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$singleBundleDll = "$env:APPDATA\Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\TaiAiAddin.dll"

function Safe-CopyDll {
    param([string]$src, [string]$dst)
    if (-not (Test-Path $src)) { return }
    $dstFolder = Split-Path -Parent $dst
    if (-not (Test-Path $dstFolder)) { New-Item -ItemType Directory -Path $dstFolder -Force | Out-Null }

    try {
        Copy-Item -Path $src -Destination $dst -Force -ErrorAction Stop
        Write-Host "  -> [OK] Đã cập nhật file chính duy nhất: $dst" -ForegroundColor Green
    }
    catch {
        try {
            $oldBak = "$dst." + [System.Guid]::NewGuid().ToString("N").Substring(0, 8) + ".old"
            Rename-Item -Path $dst -NewName $oldBak -Force -ErrorAction Stop
            Copy-Item -Path $src -Destination $dst -Force -ErrorAction Stop
            Write-Host "  -> [OK] Đã đổi tên file khóa và cập nhật file chính duy nhất: $dst" -ForegroundColor Green
        }
        catch {
            Write-Warning ("Không thể cập nhật " + $dst + ": " + $_.Exception.Message)
        }
    }
}

Write-Host "=== 1. Biên dịch 1 file chính duy nhất [$Configuration|$Platform]... ===" -ForegroundColor Cyan
& $msBuildExe $csprojPath /p:Configuration=$Configuration /p:Platform=$Platform /v:m /nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "Biên dịch thất bại!"
    exit 1
}

$outputDll = Join-Path $projectRoot "TaiAiAddin\bin\$Platform\$Configuration\TaiAiAddin.dll"
Safe-CopyDll $outputDll $singleBundleDll

# Dọn sạch các file .old đã nhả khóa trong bundle
try {
    $bundleWinDir = Split-Path -Parent $singleBundleDll
    Get-ChildItem -Path $bundleWinDir -Filter "*.old" -File -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue
    }
}
catch { }

Write-Host "=== 2. Hoàn tất cập nhật 1 file chính duy nhất TaiAiAddin.dll! ===" -ForegroundColor Green
exit 0
