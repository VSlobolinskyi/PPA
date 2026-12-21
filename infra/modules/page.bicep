// The page's Static Web App on the Free plan. The page's static files are served from Static Web Apps' global network;
// the resource's region holds only the managed Functions, which the page does not use: it calls the API on App
// Service. No repository is linked: deploy.yml uploads the built page with the resource's deployment token, which it
// reads with the deploy identity at run time, so no token is stored.

@description('The Static Web App\'s name.')
param pageName string

@description('The region of the resource: Static Web Apps offers fewer regions than App Service, and the region holds only the managed Functions.')
param location string

resource page 'Microsoft.Web/staticSites@2025-03-01' = {
  name: pageName
  location: location
  // The Free plan costs nothing, on either hosting profile: the profile changes the API's plan and database alone.
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {
    // No staging environments: the page deploys from main alone, and a pull request gets no preview.
    stagingEnvironmentPolicy: 'Disabled'
    // staticwebapp.config.json, deployed with the page, sets its routes and headers.
    allowConfigFileUpdates: true
  }
}

@description('The Static Web App\'s default host name, which Azure assigns when the resource is created.')
output hostName string = page.properties.defaultHostname

@description('The Static Web App\'s name.')
output name string = page.name
