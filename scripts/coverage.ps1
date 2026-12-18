<#
  Chạy toàn bộ unit test, đo độ phủ bằng coverlet rồi tạo báo cáo bằng reportgenerator.
  Dùng:  ./scripts/coverage.ps1          (in tóm tắt ra màn hình)
         ./scripts/coverage.ps1 -Open    (mở thêm báo cáo HTML trong trình duyệt)
  Kết quả nằm trong artifacts/coverage (dữ liệu thô) và artifacts/coverage-report (báo cáo). Thư mục artifacts/ đã được git bỏ qua.
#>
param([switch]$Open)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rawDirectory = Join-Path $root 'artifacts/coverage'
$reportDirectory = Join-Path $root 'artifacts/coverage-report'

# Xóa kết quả cũ để báo cáo không lẫn dữ liệu của lần chạy trước.
Remove-Item -Recurse -Force $rawDirectory, $reportDirectory -ErrorAction SilentlyContinue

dotnet test (Join-Path $root 'TicketHub.slnx') `
    --settings (Join-Path $root 'tests/TicketHub.UnitTests/coverlet.runsettings') `
    --collect:'XPlat Code Coverage' `
    --results-directory $rawDirectory
if ($LASTEXITCODE -ne 0) { throw 'Test thất bại, không tạo báo cáo.' }

Push-Location $root
try {
    dotnet tool restore | Out-Null
    dotnet tool run reportgenerator `
        "-reports:$rawDirectory/**/coverage.cobertura.xml" `
        "-targetdir:$reportDirectory" `
        '-reporttypes:Html;TextSummary' | Out-Null
}
finally {
    Pop-Location
}

Get-Content (Join-Path $reportDirectory 'Summary.txt')
Write-Host "`nBáo cáo HTML: $reportDirectory/index.html"

if ($Open) { Invoke-Item (Join-Path $reportDirectory 'index.html') }