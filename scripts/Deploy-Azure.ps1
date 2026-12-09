[CmdletBinding()]
param(
    [string]$ResourceGroup = 'rg-u54-2330241',
    [string]$Location = 'canadacentral',
    [string]$AppLocation = 'westus',
    [string]$Prefix = 'u54-2330241',
    [string]$RegistryName = 'u542330241acr',
    [string]$ImageTag = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss'),
    [string]$AzureCliPython,
    [switch]$SkipImageBuild,
    [switch]$SkipHealthWait
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $AppLocation) { $AppLocation = $Location }
$parameterPath = Join-Path ([IO.Path]::GetTempPath()) ("eventticketing-$([Guid]::NewGuid().ToString('N')).parameters.json")

function Invoke-Az {
    $Arguments = @($args)
    if ($AzureCliPython) { $result = & $AzureCliPython -m azure.cli @Arguments }
    else { $result = & az @Arguments }
    if ($LASTEXITCODE -ne 0) { throw "Azure command failed: $($Arguments[0]) $($Arguments[1])" }
    $result
}

function New-DeploymentSecret {
    'Et1!' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
}

function Read-VaultSecret([string]$Name) {
    (Invoke-Az keyvault secret show --vault-name "$Prefix-kv" --name $Name --query value -o tsv --only-show-errors).Trim()
}

function Wait-ForHealth([string]$Url) {
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    $attempt = 0
    do {
        try {
            if ((Invoke-WebRequest -Uri "$Url/health" -TimeoutSec 15 -UseBasicParsing).StatusCode -eq 200) {
                Write-Output "Healthy: $Url"
                return
            }
        } catch { }
        $attempt++
        if ($attempt % 5 -eq 0) { Write-Output "Waiting for $Url to start..." }
        Start-Sleep -Seconds 5
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Health check timed out: $Url/health. Check container logs and Key Vault reference status."
}

Push-Location $root
try {
    $account = Invoke-Az account show -o json --only-show-errors | ConvertFrom-Json
    Write-Output "Using subscription: $($account.name)"
    $deployerId = (Invoke-Az ad signed-in-user show --query id -o tsv --only-show-errors).Trim()
    foreach ($provider in @('Microsoft.Web','Microsoft.Sql','Microsoft.KeyVault','Microsoft.Insights','Microsoft.OperationalInsights','Microsoft.ContainerRegistry')) {
        Invoke-Az provider register --namespace $provider --only-show-errors -o none
    }
    Invoke-Az group create --name $ResourceGroup --location $Location --tags Course=420-U54-LA Project=EventTicketing --only-show-errors -o none
    $registries = Invoke-Az acr list --resource-group $ResourceGroup --query "[?name=='$RegistryName'].name" -o tsv --only-show-errors
    if (-not $registries) {
        Invoke-Az acr create --resource-group $ResourceGroup --name $RegistryName --location $Location --sku Basic --admin-enabled false --only-show-errors -o none
    }
    $loginServer = (Invoke-Az acr show --resource-group $ResourceGroup --name $RegistryName --query loginServer -o tsv --only-show-errors).Trim()

    if (-not $SkipImageBuild) {
        Invoke-Az acr login --name $RegistryName --only-show-errors -o none
        foreach ($service in @('Api','Web')) {
            $image = "$loginServer/eventticketing/$($service.ToLowerInvariant()):$ImageTag"
            & docker build --platform linux/amd64 -f "src/EventTicketing.$service/Dockerfile" -t $image .
            if ($LASTEXITCODE -ne 0) { throw "Docker build failed for $service." }
            & docker push $image
            if ($LASTEXITCODE -ne 0) { throw "Docker push failed for $service." }
        }
    }

    # Reuse existing secrets on redeploy; never silently replace the demo passwords.
    $vaults = Invoke-Az keyvault list --resource-group $ResourceGroup --query "[?name=='$Prefix-kv'].name" -o tsv --only-show-errors
    if ($vaults) {
        $existingConnection = Read-VaultSecret 'sql-connection'
        $connectionBuilder = [System.Data.Common.DbConnectionStringBuilder]::new()
        $connectionBuilder.set_ConnectionString($existingConnection)
        $sqlPassword = [string]$connectionBuilder['Password']
        $jwtKey = Read-VaultSecret 'jwt-signing-key'
        $adminPassword = Read-VaultSecret 'demo-admin-password'
        $memberPassword = Read-VaultSecret 'demo-member-password'
    } else {
        $sqlPassword = New-DeploymentSecret
        $jwtKey = New-DeploymentSecret
        $adminPassword = New-DeploymentSecret
        $memberPassword = New-DeploymentSecret
    }

    $clientIp = (Invoke-RestMethod -Uri 'https://api.ipify.org' -TimeoutSec 20).Trim()
    $parameters = @{
        location = @{ value = $Location }
        appLocation = @{ value = $AppLocation }
        prefix = @{ value = $Prefix }
        registryName = @{ value = $RegistryName }
        imageTag = @{ value = $ImageTag }
        sqlAdminPassword = @{ value = $sqlPassword }
        jwtSigningKey = @{ value = $jwtKey }
        adminPassword = @{ value = $adminPassword }
        memberPassword = @{ value = $memberPassword }
        deployerObjectId = @{ value = $deployerId }
        clientIp = @{ value = $clientIp }
    }
    $document = @{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'; parameters = $parameters }
    [IO.File]::WriteAllText($parameterPath, ($document | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
    Invoke-Az deployment group validate --resource-group $ResourceGroup --template-file infra/main.bicep --parameters "@$parameterPath" --only-show-errors -o none
    $deployment = Invoke-Az deployment group create --name "eventticketing-$ImageTag" --resource-group $ResourceGroup --template-file infra/main.bicep --parameters "@$parameterPath" --only-show-errors -o json | ConvertFrom-Json
    Write-Output 'Azure resource deployment completed.'

    # SQL permits the reported app addresses instead of every Azure service.
    $ips = foreach ($app in @("$Prefix-api", "$Prefix-mvc")) {
        (Invoke-Az webapp show --resource-group $ResourceGroup --name $app --query possibleOutboundIpAddresses -o tsv --only-show-errors) -split ','
    }
    $ips = @($ips | Where-Object { $_ } | Sort-Object -Unique)
    $existingRules = Invoke-Az sql server firewall-rule list --resource-group $ResourceGroup --server "$Prefix-sql" --only-show-errors -o json | ConvertFrom-Json
    $allowedIps = [Collections.Generic.HashSet[string]]::new()
    foreach ($rule in $existingRules) {
        if ($rule.startIpAddress -eq $rule.endIpAddress) { $null = $allowedIps.Add($rule.startIpAddress) }
    }
    $missingIps = @($ips | Where-Object { -not $allowedIps.Contains($_) })
    Write-Output "SQL firewall: $($ips.Count - $missingIps.Count) app addresses already allowed; $($missingIps.Count) rules to add."
    foreach ($ip in $missingIps) {
        # An address-based name cannot overwrite a different legacy rule when address order changes.
        $ruleName = 'AppService-' + $ip.Replace('.', '-')
        Invoke-Az sql server firewall-rule create --resource-group $ResourceGroup --server "$Prefix-sql" --name $ruleName --start-ip-address $ip --end-ip-address $ip --only-show-errors -o none
    }

    foreach ($app in @("$Prefix-api", "$Prefix-mvc")) {
        Write-Output "Refreshing settings and restarting $app..."
        Invoke-Az webapp log config --resource-group $ResourceGroup --name $app --docker-container-logging filesystem --only-show-errors -o none
        $appId = (Invoke-Az webapp show --resource-group $ResourceGroup --name $app --query id -o tsv --only-show-errors).Trim()
        Invoke-Az rest --method post --uri "https://management.azure.com$appId/config/configreferences/appsettings/refresh?api-version=2022-03-01" --only-show-errors -o none
        Invoke-Az webapp restart --resource-group $ResourceGroup --name $app --only-show-errors -o none
    }

    $outputs = $deployment.properties.outputs
    $result = [ordered]@{
        deployedAtUtc = [DateTime]::UtcNow.ToString('o')
        subscriptionId = $account.id
        resourceGroup = $ResourceGroup
        location = $Location
        appLocation = $AppLocation
        registry = $loginServer
        imageTag = $ImageTag
        webUrl = $outputs.webUrl.value
        apiUrl = $outputs.apiUrl.value
        sqlServer = $outputs.sqlServer.value
        database = $outputs.databaseName.value
        keyVault = $outputs.keyVaultName.value
        applicationInsights = $outputs.insightsName.value
        workspace = $outputs.workspaceName.value
    }
    $result | ConvertTo-Json | Set-Content -LiteralPath 'deployment-result.json' -Encoding utf8
    if (-not $SkipHealthWait) {
        Wait-ForHealth $result.apiUrl
        Wait-ForHealth $result.webUrl
    }
    Write-Output 'Public resource details saved to deployment-result.json. No secrets are included.'
    Write-Output "MVC: $($result.webUrl)"
    Write-Output "API: $($result.apiUrl)"
} finally {
    if (Test-Path -LiteralPath $parameterPath) { Remove-Item -LiteralPath $parameterPath -Force }
    $sqlPassword = $jwtKey = $adminPassword = $memberPassword = $existingConnection = $null
    Pop-Location
}
