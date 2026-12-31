# Build context: the repository root.
FROM mcr.microsoft.com/dotnet/aspnet:11.0.1 AS base
WORKDIR /app
EXPOSE 8080
# New named volumes copy this ownership, so the app user can write to them.
RUN mkdir -p /data/images /data/keys && chown -R $APP_UID:$APP_UID /data
USER $APP_UID

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
WORKDIR /src
# Project and central files first, so that restore is cached until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Common/Common.csproj Common/
COPY DataAccess/DataAccess.csproj DataAccess/
COPY Business/Business.csproj Business/
COPY HotelManagementSystem.Components/HotelManagementSystem.Components.csproj HotelManagementSystem.Components/
COPY HotelManagementSystem.BlazorServer/HotelManagementSystem.BlazorServer.csproj HotelManagementSystem.BlazorServer/
RUN dotnet restore HotelManagementSystem.BlazorServer/HotelManagementSystem.BlazorServer.csproj
COPY Common/ Common/
COPY DataAccess/ DataAccess/
COPY Business/ Business/
COPY HotelManagementSystem.Components/ HotelManagementSystem.Components/
# Host code that the admin project compiles in from the API project.
COPY HotelManagementSystem.Api/Infrastructure/Shared/ HotelManagementSystem.Api/Infrastructure/Shared/
COPY HotelManagementSystem.BlazorServer/ HotelManagementSystem.BlazorServer/
# No --no-restore: the SDK adds the package holding _framework/blazor.web.js only when the .razor files are
# present at restore time, so the early restore above would leave the script out. This pass reuses that cache.
RUN dotnet publish HotelManagementSystem.BlazorServer/HotelManagementSystem.BlazorServer.csproj -c Release -o /app/publish -p:UseAppHost=false

FROM base AS final
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "HotelManagementSystem.BlazorServer.dll"]
