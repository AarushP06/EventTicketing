$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $root '.env'
if (Test-Path -LiteralPath $target) {
    Write-Output 'The local .env already exists; keeping its credentials.'
    return
}

function New-LocalSecret {
    'Et1!' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
}

$content = @(
    "SQL_PASSWORD=$(New-LocalSecret)"
    "JWT_SIGNING_KEY=$(New-LocalSecret)"
    "DEMO_ADMIN_PASSWORD=$(New-LocalSecret)"
    "DEMO_MEMBER_PASSWORD=$(New-LocalSecret)"
    'WEB_PORT=5080'
    'API_PORT=5081'
    'SQL_PORT=14333'
    'IMAGE_PREFIX=eventticketing'
    'IMAGE_TAG=dev'
)
[IO.File]::WriteAllLines($target, $content, [Text.UTF8Encoding]::new($false))
Write-Output 'Created the ignored .env with random local credentials.'
Write-Output 'Start the system with: docker compose up --build -d'
Write-Output 'Local demo passwords are in .env; do not commit or submit it.'
