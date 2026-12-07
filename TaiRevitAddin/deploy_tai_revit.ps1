$ErrorActionPreference = "Stop"
$ProjDir = $PSScriptRoot
$Csproj = Join-Path $ProjDir "TaiRevitAddin.csproj"
$DotnetExe = if (Test-Path "C:\Users\Admin\.dotnet\dotnet.exe") { "C:\Users\Admin\.dotnet\dotnet.exe" } else { (Get-Command dotnet).Source }

Write-Host "==================================================================" -ForegroundColor Cyan
Write-Host " TaiRevitAddin (SINGLE FILE ONLY) - Build, Deploy & Hot-Reload" -ForegroundColor Cyan
Write-Host "==================================================================" -ForegroundColor Cyan

# 1. Build 1 file duy nhất: TaiRevitAddin.dll
& $DotnetExe build "$Csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Build TaiRevitAddin failed!" }

$builtDll = Join-Path $ProjDir "bin\Release\net8.0-windows\TaiRevitAddin.dll"
$addinDir = "$env:APPDATA\Autodesk\Revit\Addins\2025"
New-Item -ItemType Directory -Path $addinDir -Force | Out-Null

# Dọn sạch mọi file phụ nếu còn sót (chỉ giữ duy nhất TaiRevitAddin.dll + TaiRevitAddin.addin)
Remove-Item (Join-Path $addinDir "TaiRevitAddin.deps.json") -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $addinDir "TaiRevitCore.dll") -Force -ErrorAction SilentlyContinue

# 2. Ghi đè trực tiếp 1 file duy nhất TaiRevitAddin.dll (TUYỆT ĐỐI KHÔNG đẻ file phụ trong Addins\2025!)
$targetDll = Join-Path $addinDir "TaiRevitAddin.dll"
try {
    Copy-Item $builtDll $targetDll -Force
    Write-Host ">> Đã cập nhật trực tiếp 1 file duy nhất: $targetDll" -ForegroundColor Green
} catch {
    try {
        Move-Item $targetDll (Join-Path $env:TEMP "TaiRevitAddin_old_$(Get-Date -Format 'yyyyMMddHHmmss').dll") -Force
        Copy-Item $builtDll $targetDll -Force
        Write-Host ">> Đã thay thế sạch 1 file duy nhất (không đẻ file thừa trong Addins\2025)!" -ForegroundColor Green
    } catch {
        Write-Host ">> Nạp nóng trực tiếp từ bin\Release\TaiRevitAddin.dll!" -ForegroundColor Yellow
    }
}

$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>NTT REVIT AI (TaiRevitAddin)</Name>
    <Assembly>$targetDll</Assembly>
    <AddInId>9F4C2A17-5E81-4D2B-9A63-7C1D4B82E506</AddInId>
    <FullClassName>TaiRevitAddin.App</FullClassName>
    <VendorId>NTT_TOOLS</VendorId>
    <VendorDescription>NTT REVIT AI - Single-File Hot-Reload Revit Control &amp; MCP Bridge (Port 5006)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[System.IO.File]::WriteAllText((Join-Path $addinDir "TaiRevitAddin.addin"), $manifest, [System.Text.Encoding]::UTF8)

# 3. Tự động Hot-Reload trực tiếp vào Thanh Bên đang ghim (KHÔNG tự bật cửa sổ nổi trùng lặp!)
try {
    $hr = Invoke-RestMethod -Uri "http://127.0.0.1:5006/hotreload" -Method Post -TimeoutSec 4
    if ($hr.success) {
        Write-Host ">> LIVE HOT-RELOAD OK: $($hr.message)" -ForegroundColor Green
    } else {
        Write-Host ">> Đã cập nhật TaiRevitAddin.dll (bấm nút Hot-Reload trên Thanh Bên hoặc khởi động lại Revit 1 lần để nạp Host mới)." -ForegroundColor Yellow
    }
} catch {
    Write-Host ">> Đã cập nhật TaiRevitAddin.dll sẵn sàng cho lần mở Revit tiếp theo." -ForegroundColor Yellow
}

Write-Host ">> DONE (SINGLE FILE LOCKED - NO DUPLICATE WINDOW)!" -ForegroundColor Green
