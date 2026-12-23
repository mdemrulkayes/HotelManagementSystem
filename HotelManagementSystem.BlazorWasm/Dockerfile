# Build context: the repository root.
FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Common/Common.csproj Common/
COPY HotelManagementSystem.Components/HotelManagementSystem.Components.csproj HotelManagementSystem.Components/
COPY HotelManagementSystem.BlazorWasm/HotelManagementSystem.BlazorWasm.csproj HotelManagementSystem.BlazorWasm/
RUN dotnet restore HotelManagementSystem.BlazorWasm/HotelManagementSystem.BlazorWasm.csproj
COPY Common/ Common/
COPY HotelManagementSystem.Components/ HotelManagementSystem.Components/
COPY HotelManagementSystem.BlazorWasm/ HotelManagementSystem.BlazorWasm/
RUN dotnet publish HotelManagementSystem.BlazorWasm/HotelManagementSystem.BlazorWasm.csproj -c Release --no-restore -o /app/publish
# appsettings*.json is written at container start. A published or precompressed copy would win over it.
RUN rm -f /app/publish/wwwroot/appsettings*.json*
# An inline import map needs its hash in the Content-Security-Policy. The file stays empty if there is none.
RUN perl -0ne 'print $1 if /<script type="importmap"[^>]*>(.*?)<\/script>/s' /app/publish/wwwroot/index.html > /tmp/importmap \
    && mkdir -p /app/nginx \
    && if [ -s /tmp/importmap ]; then echo "'sha256-$(openssl dgst -sha256 -binary /tmp/importmap | base64)'" > /app/nginx/importmap.sha; else : > /app/nginx/importmap.sha; fi \
    && sed 's/\r$//' HotelManagementSystem.BlazorWasm/docker/40-hms-config.sh > /app/nginx/40-hms-config.sh \
    && sed 's/\r$//' HotelManagementSystem.BlazorWasm/docker/nginx.conf > /app/nginx/default.conf \
    && chmod 0755 /app/nginx/40-hms-config.sh

FROM nginxinc/nginx-unprivileged:1.30-alpine AS final
COPY --from=build /app/nginx/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/nginx/40-hms-config.sh /docker-entrypoint.d/40-hms-config.sh
COPY --from=build /app/nginx/importmap.sha /etc/nginx/hms-importmap.sha
COPY --from=build /app/publish/wwwroot /usr/share/nginx/html
EXPOSE 8080
