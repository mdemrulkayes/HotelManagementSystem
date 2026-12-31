# Build context: the repository root. Also used by hms-db-setup (argument --setup).
FROM mcr.microsoft.com/dotnet/aspnet:11.0.1 AS base
WORKDIR /app
EXPOSE 8080
# New named volumes copy this ownership, so the app user can write to them.
RUN mkdir -p /data/images /data/reports && chown -R $APP_UID:$APP_UID /data
USER $APP_UID

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
WORKDIR /src
# Project and central files first, so that restore is cached until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Common/Common.csproj Common/
COPY DataAccess/DataAccess.csproj DataAccess/
COPY Business/Business.csproj Business/
COPY HotelManagementSystem.Api/HotelManagementSystem.Api.csproj HotelManagementSystem.Api/
RUN dotnet restore HotelManagementSystem.Api/HotelManagementSystem.Api.csproj
COPY Common/ Common/
COPY DataAccess/ DataAccess/
COPY Business/ Business/
COPY HotelManagementSystem.Api/ HotelManagementSystem.Api/
RUN dotnet publish HotelManagementSystem.Api/HotelManagementSystem.Api.csproj -c Release --no-restore -o /app/publish -p:UseAppHost=false

FROM base AS final
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "HotelManagementSystem.Api.dll"]
