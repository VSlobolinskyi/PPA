# The API's container image: the .NET SDK restores in locked mode and publishes src/PpaSettlement.Api, and the ASP.NET
# Core runtime runs the published output alone, as a user other than root, on port 8080. Both base images are pinned
# by the digest of their multi-arch index; the tag beside each is for the reader.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:90e7fd8e883c907d946b623372587fbca8c4f89e10823881f38409610c907fde AS build
WORKDIR /src

# The restore first, from the files it reads, so a change to the code alone reuses the restored layer. Locked mode
# fails rather than resolve anything the lock files do not hold.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/PpaSettlement.Core/PpaSettlement.Core.csproj src/PpaSettlement.Core/packages.lock.json src/PpaSettlement.Core/
COPY src/PpaSettlement.Data/PpaSettlement.Data.csproj src/PpaSettlement.Data/packages.lock.json src/PpaSettlement.Data/
COPY src/PpaSettlement.Api/PpaSettlement.Api.csproj src/PpaSettlement.Api/packages.lock.json src/PpaSettlement.Api/
RUN dotnet restore src/PpaSettlement.Api/PpaSettlement.Api.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/PpaSettlement.Api/PpaSettlement.Api.csproj --no-restore --configuration Release \
    --output /app -p:ContinuousIntegrationBuild=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:db6fcdd710c211641d62440426fc18c60a374901a3d50a9861efb033d09dfd5c AS runtime
WORKDIR /app
COPY --from=build /app ./

# The commit the image is built from, which /health names (configuration's Build:Commit); empty, it names none.
ARG BUILD_COMMIT
ENV Build__Commit=$BUILD_COMMIT

# The base image's non-root user (APP_UID) and its port, 8080 (ASPNETCORE_HTTP_PORTS).
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PpaSettlement.Api.dll"]
