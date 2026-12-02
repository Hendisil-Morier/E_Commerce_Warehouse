$mysqlPath = "C:\laragon\bin\mysql\mysql-8.4.3-winx64\bin\mysql.exe"
$scriptsDir = "V:\Thực Tập\E_Commerce_Warehouse\database\scripts"

$scripts = @(
    "01_CreateDatabase.sql",
    "02_CreateTables.sql",
    "03_CreateForeignKeys.sql",
    "04_CreateIndexes.sql",
    "05_TriggersAndViews.sql",
    "06_SeedData.sql"
)

Write-Host "=== Bắt đầu nạp dữ liệu vào MySQL Laragon ===" -ForegroundColor Cyan

foreach ($file in $scripts) {
    $fullPath = Join-Path $scriptsDir $file
    if (Test-Path $fullPath) {
        Write-Host "-> Đang chạy: $file ..." -ForegroundColor Yellow
        Get-Content $fullPath -Encoding UTF8 | & $mysqlPath -u root
        if ($LASTEXITCODE -ne 0) {
            Write-Host "Cảnh báo khi chạy $file (Exit code: $LASTEXITCODE)" -ForegroundColor Red
        } else {
            Write-Host "   Thành công!" -ForegroundColor Green
        }
    } else {
        Write-Host "Không tìm thấy file: $fullPath" -ForegroundColor Red
    }
}

Write-Host "=== Hoàn tất nạp dữ liệu Database ECommerceWarehouse! ===" -ForegroundColor Green
