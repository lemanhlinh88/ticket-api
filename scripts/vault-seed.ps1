<#
.SYNOPSIS
  Nạp secret mẫu của Development vào Vault dev trong Docker (B11).
.DESCRIPTION
  Đọc các giá trị secret đang nằm trong appsettings.Development.json (chuỗi kết nối, khóa ký JWT, mật khẩu tra cứu LDAP, secret client dịch vụ, khóa riêng ký XML)
  rồi ghi vào secret secret/tickethub của Vault, để API chạy với Vault__Enabled=true lấy chúng từ Vault. Không in giá trị secret ra màn hình.
  Chỉ dùng cho máy học: Vault dev lưu trong bộ nhớ, dừng container là mất, nạp lại bằng chính script này.
#>
[CmdletBinding()]
param(
    [string] $SettingsPath = (Join-Path $PSScriptRoot '../src/TicketHub.API/appsettings.Development.json'),
    [string] $ComposeService = 'vault'
)

$ErrorActionPreference = 'Stop'

# Tìm theo tên dịch vụ trong docker-compose (không phụ thuộc phiên bản image).
$container = docker ps --filter "label=com.docker.compose.service=$ComposeService" --format '{{.Names}}' | Select-Object -First 1
if (-not $container) { throw "Không thấy container Vault đang chạy. Chạy: docker compose up -d vault" }

$settings = Get-Content $SettingsPath -Raw | ConvertFrom-Json
if (-not $settings.Vault.Token) { throw "Thiếu Vault:Token trong $SettingsPath." }

# Khóa nào có trong file Development thì nạp lên Vault, đúng tên khóa cấu hình.
$wanted = [ordered]@{
    'ConnectionStrings:TicketHub' = $settings.ConnectionStrings.TicketHub
    'Jwt:SigningKey'              = $settings.Jwt.SigningKey
    'Ldap:BindPassword'           = $settings.Ldap.BindPassword
    'ServiceAuth:ClientSecret'    = $settings.ServiceAuth.ClientSecret
    'XmlSigning:PrivateKeyPem'    = $settings.XmlSigning.PrivateKeyPem
}

$pairs = @()
foreach ($key in $wanted.Keys) {
    if ($wanted[$key]) { $pairs += "$key=$($wanted[$key])" }
}
if ($pairs.Count -eq 0) { throw 'Không có secret nào để nạp.' }

docker exec -e VAULT_ADDR=http://127.0.0.1:8200 -e "VAULT_TOKEN=$($settings.Vault.Token)" $container vault kv put -mount=secret tickethub @pairs | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Ghi secret vào Vault thất bại.' }

Write-Host "Đã nạp $($pairs.Count) khóa vào secret/tickethub: $(($wanted.Keys | Where-Object { $wanted[$_] }) -join ', ')"
Write-Host 'Chạy API với Vault: $env:Vault__Enabled = ''true''; dotnet run --project src/TicketHub.API'