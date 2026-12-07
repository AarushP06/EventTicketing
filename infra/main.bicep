@description('Region allowed by the student subscription.')
param location string = resourceGroup().location
param appLocation string = 'westus'
param prefix string = 'u54-2330241'
param registryName string = 'u542330241acr'
param imageTag string
param sqlAdminLogin string = 'eventticketingadmin'
@secure()
param sqlAdminPassword string
@secure()
param jwtSigningKey string
@secure()
param adminPassword string
@secure()
param memberPassword string
param deployerObjectId string
@description('Optional current client IP for SQL verification; leave empty to omit.')
param clientIp string = ''

var webName = '${prefix}-mvc'
var apiName = '${prefix}-api'
var dbName = '${prefix}-db'
var sqlName = '${prefix}-sql'
var vaultName = '${prefix}-kv'
var sqlHost = '${sqlName}${environment().suffixes.sqlServerHostname}'
var sqlConnection = 'Server=tcp:${sqlHost},1433;Initial Catalog=${dbName};User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;'
var vaultSecretsUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
var vaultSecretsOfficer = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7')
var acrPull = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

// The deployment script creates the registry first so images exist before the apps start.
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: '${prefix}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.1') }
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
  }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    publicNetworkAccess: 'Enabled'
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: sqlName
  location: location
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sql
  name: dbName
  location: location
  sku: { name: 'Basic', tier: 'Basic', capacity: 5 }
  properties: { maxSizeBytes: 2147483648 }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${prefix}-plan'
  location: appLocation
  kind: 'linux'
  sku: { name: 'B1', tier: 'Basic', capacity: 1 }
  properties: { reserved: true }
}

var appDefinitions = [
  { name: apiName, image: 'api' }
  { name: webName, image: 'web' }
]
resource apps 'Microsoft.Web/sites@2023-12-01' = [for app in appDefinitions: {
  name: app.name
  location: appLocation
  kind: 'app,linux,container'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOCKER|${registry.properties.loginServer}/eventticketing/${app.image}:${imageTag}'
      acrUseManagedIdentityCreds: true
      alwaysOn: true
      healthCheckPath: '/health'
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
    }
  }
}]

resource pullRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (app, i) in appDefinitions: {
  name: guid(registry.id, apps[i].id, 'AcrPull')
  scope: registry
  properties: {
    roleDefinitionId: acrPull
    principalId: apps[i].identity.principalId
    principalType: 'ServicePrincipal'
  }
}]

resource vaultReadRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (app, i) in appDefinitions: {
  name: guid(vault.id, apps[i].id, 'SecretsUser')
  scope: vault
  properties: {
    roleDefinitionId: vaultSecretsUser
    principalId: apps[i].identity.principalId
    principalType: 'ServicePrincipal'
  }
}]

resource deployerVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, deployerObjectId, 'SecretsOfficer')
  scope: vault
  properties: {
    roleDefinitionId: vaultSecretsOfficer
    principalId: deployerObjectId
    principalType: 'User'
  }
}

var secretValues = [
  { name: 'sql-connection', value: sqlConnection }
  { name: 'jwt-signing-key', value: jwtSigningKey }
  { name: 'demo-admin-password', value: adminPassword }
  { name: 'demo-member-password', value: memberPassword }
]
resource secrets 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = [for secret in secretValues: {
  parent: vault
  name: secret.name
  properties: { value: secret.value }
}]

var baseSettings = {
  ASPNETCORE_ENVIRONMENT: 'Production'
  ASPNETCORE_HTTP_PORTS: '8080'
  ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true'
  WEBSITES_PORT: '8080'
  WEBSITES_CONTAINER_START_TIME_LIMIT: '600'
  APPLICATIONINSIGHTS_CONNECTION_STRING: insights.properties.ConnectionString
  Jwt__SigningKey: '@Microsoft.KeyVault(SecretUri=${vault.properties.vaultUri}secrets/jwt-signing-key/)'
}
resource apiSettings 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: apps[0]
  name: 'appsettings'
  properties: union(baseSettings, {
    OTEL_SERVICE_NAME: apiName
    ConnectionStrings__EventsConnection: '@Microsoft.KeyVault(SecretUri=${vault.properties.vaultUri}secrets/sql-connection/)'
    Database__ApplyMigrationsOnStartup: 'true'
    Database__SeedSampleData: 'true'
  })
  dependsOn: [secrets, vaultReadRoles, pullRoles, database]
}

resource webSettings 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: apps[1]
  name: 'appsettings'
  properties: union(baseSettings, {
    OTEL_SERVICE_NAME: webName
    ConnectionStrings__IdentityConnection: '@Microsoft.KeyVault(SecretUri=${vault.properties.vaultUri}secrets/sql-connection/)'
    Api__BaseUrl: 'https://${apps[0].properties.defaultHostName}/'
    Api__UseFakeApi: 'false'
    SeedUsers__AdminEmail: 'admin@eventticketing.test'
    SeedUsers__AdminPassword: '@Microsoft.KeyVault(SecretUri=${vault.properties.vaultUri}secrets/demo-admin-password/)'
    SeedUsers__MemberEmail: 'member@eventticketing.test'
    SeedUsers__MemberPassword: '@Microsoft.KeyVault(SecretUri=${vault.properties.vaultUri}secrets/demo-member-password/)'
    WEBSITES_ENABLE_APP_SERVICE_STORAGE: 'true'
    DataProtection__KeysDirectory: '/home/data-protection-keys'
  })
  dependsOn: [secrets, vaultReadRoles, pullRoles, database]
}

// Deploy-Azure.ps1 adds the apps' reported outbound addresses after app creation.
resource clientSqlRule 'Microsoft.Sql/servers/firewallRules@2023-08-01' = if (!empty(clientIp)) {
  parent: sql
  name: 'CurrentDeploymentClient'
  properties: { startIpAddress: clientIp, endIpAddress: clientIp }
}

output webUrl string = 'https://${apps[1].properties.defaultHostName}'
output apiUrl string = 'https://${apps[0].properties.defaultHostName}'
output sqlServer string = sqlHost
output databaseName string = database.name
output keyVaultName string = vault.name
output insightsName string = insights.name
output workspaceName string = workspace.name
