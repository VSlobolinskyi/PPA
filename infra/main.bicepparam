// Every id comes from the environment, so the repository holds none. A variable that is not set fails the deployment
// before it starts.
using 'main.bicep'

// The hosting profile, free unless PPA_PROFILE says paid.
param profile = readEnvironmentVariable('PPA_PROFILE', 'free')
param image = readEnvironmentVariable('PPA_IMAGE')
param sqlAdminGroupId = readEnvironmentVariable('SQL_ADMIN_GROUP_ID')
param sqlAdminGroupName = readEnvironmentVariable('SQL_ADMIN_GROUP_NAME')
