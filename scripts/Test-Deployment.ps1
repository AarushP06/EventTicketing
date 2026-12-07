param(
    [string]$WebUrl = 'http://localhost:5080',
    [string]$ApiUrl = 'http://localhost:5081',
    [string]$VaultName,
    [string]$AzureCliPython,
    [string]$ResultsFile = 'artifacts/smoke/local.json'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
function Read-SmokeSecret([string]$Name) {
    if ($AzureCliPython) { $value = & $AzureCliPython -m azure.cli keyvault secret show --vault-name $VaultName --name $Name --query value -o tsv --only-show-errors }
    else { $value = & az keyvault secret show --vault-name $VaultName --name $Name --query value -o tsv --only-show-errors }
    if ($LASTEXITCODE -ne 0) { throw 'Could not load the smoke-test credentials from Key Vault.' }
    $value.Trim()
}
Push-Location $root
try {
    if ($VaultName) {
        $env:SMOKE_ADMIN_PASSWORD = Read-SmokeSecret 'demo-admin-password'
        $env:SMOKE_MEMBER_PASSWORD = Read-SmokeSecret 'demo-member-password'
        $env:SMOKE_JWT_SIGNING_KEY = Read-SmokeSecret 'jwt-signing-key'
    } else {
        $local = @{}
        foreach ($line in (Get-Content -LiteralPath '.env')) {
            if ($line -match '^([A-Z_]+)=(.*)$') { $local[$Matches[1]] = $Matches[2] }
        }
        $env:SMOKE_ADMIN_PASSWORD = $local.DEMO_ADMIN_PASSWORD
        $env:SMOKE_MEMBER_PASSWORD = $local.DEMO_MEMBER_PASSWORD
        $env:SMOKE_JWT_SIGNING_KEY = $local.JWT_SIGNING_KEY
    }
    & dotnet run --project tools/EventTicketing.SmokeTests -c Release -- $WebUrl $ApiUrl $ResultsFile
    if ($LASTEXITCODE -ne 0) { throw 'Deployment smoke checks failed. See the result file.' }
} finally {
    Remove-Item Env:SMOKE_ADMIN_PASSWORD,Env:SMOKE_MEMBER_PASSWORD,Env:SMOKE_JWT_SIGNING_KEY -ErrorAction SilentlyContinue
    Pop-Location
}
