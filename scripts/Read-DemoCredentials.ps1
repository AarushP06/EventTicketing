param([string]$VaultName = 'u54-2330241-kv', [string]$AzureCliPython)
$ErrorActionPreference = 'Stop'
foreach ($account in @(@{Role='Admin';Secret='demo-admin-password';Email='admin@eventticketing.test'}, @{Role='Member';Secret='demo-member-password';Email='member@eventticketing.test'})) {
    Write-Output "$($account.Role): $($account.Email)"
    if ($AzureCliPython) { & $AzureCliPython -m azure.cli keyvault secret show --vault-name $VaultName --name $account.Secret --query value -o tsv --only-show-errors }
    else { & az keyvault secret show --vault-name $VaultName --name $account.Secret --query value -o tsv --only-show-errors }
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the demo credential. Verify the signed-in account and Key Vault permissions.' }
}
