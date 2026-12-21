// Every id comes from the environment, so the repository holds none. A variable that is not set fails the deployment
// before it starts.
using 'main.bicep'

// Every resource but the page's is created in Japan West. The region is set here rather than taken from the resource
// group, since the group may be in another region: a resource group's region is where Azure keeps the group's own
// metadata, not where its resources must be.
param location = 'japanwest'

// The page's Static Web App is in East Asia, the region nearest Japan that Static Web Apps offers: Japan West is not
// among its regions. Static Web Apps is a global service whose static content is served worldwide; its region holds
// only the managed Azure Functions, which the page does not use.
param pageLocation = 'eastasia'

// The hosting profile, free unless PPA_PROFILE says paid.
param profile = readEnvironmentVariable('PPA_PROFILE', 'free')
param image = readEnvironmentVariable('PPA_IMAGE')
param sqlAdminGroupId = readEnvironmentVariable('SQL_ADMIN_GROUP_ID')
param sqlAdminGroupName = readEnvironmentVariable('SQL_ADMIN_GROUP_NAME')

// The free-tier databases on the SQL server, comma-separated, and the one the web app uses: the deploy and the
// database move workflows read both from Azure before each deployment (the server's database list, and the app's
// connection setting). A first deployment, with no server yet, names the database it creates in both.
param databaseNames = split(readEnvironmentVariable('PPA_DATABASES'), ',')
param appDatabaseName = readEnvironmentVariable('PPA_APP_DATABASE')

// The owner's address for the alerts: an environment secret, read only by the deploy workflow's run. A local
// preview sets a placeholder under the reserved .invalid domain.
param alertEmail = readEnvironmentVariable('ALERT_EMAIL')
