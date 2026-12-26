# syntax=docker/dockerfile:1

# The build runs on the platform of the builder: the published app is portable, so the image for arm64 needs no emulation here.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG Channel=local
ARG BuildNumber=0
ARG BuildDate=
WORKDIR /src

# The packages first, so that a change in the code does not load them again.
COPY ["global.json", "Directory.Build.props", "./"]
COPY ["lib/MatUi/MatUi.csproj", "lib/MatUi/"]
COPY ["src/MatTransform.Engine/MatTransform.Engine.csproj", "src/MatTransform.Engine/"]
COPY ["src/MatTransform.Core/MatTransform.Core.csproj", "src/MatTransform.Core/"]
COPY ["src/MatTransform.Infrastructure/MatTransform.Infrastructure.csproj", "src/MatTransform.Infrastructure/"]
COPY ["src/MatTransform.Web/MatTransform.Web.csproj", "src/MatTransform.Web/"]
RUN dotnet restore "src/MatTransform.Web/MatTransform.Web.csproj"

COPY lib lib
COPY src src
# Without a BuildDate it is today, so the version never ends in "-".
RUN dotnet publish "src/MatTransform.Web/MatTransform.Web.csproj" -c Release -o /app/publish --no-restore -p:UseAppHost=false \
    -p:Channel="$Channel" -p:BuildNumber="$BuildNumber" -p:BuildDate="${BuildDate:-$(date -u +%Y%m%d)}"

# The full image: the smaller ones have no time zones and compare text without the rules of a language.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

LABEL org.opencontainers.image.title="MatTransform" \
      org.opencontainers.image.description="Turns price lists into your own fields, on your own server" \
      org.opencontainers.image.source="https://github.com/Real-TTX/MatTransform"

WORKDIR /app

# ASPNETCORE_HTTP_PORTS is also where the health check looks. Uploads pass through ASPNETCORE_TEMP: they are too large for the memory.
ENV ASPNETCORE_HTTP_PORTS=7130 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_TEMP=/data/tmp \
    DOTNET_gcServer=0 \
    DataDirectory=/data \
    TimeZone=Europe/Berlin

EXPOSE 7130

COPY --from=build /app/publish .

# The only place the app writes to. The database is the other container.
RUN mkdir -p /data/keys /data/files /data/backups /data/tmp && chown -R "$APP_UID:$APP_UID" /data
VOLUME /data
USER $APP_UID

# The app asks itself, so the image needs no curl.
HEALTHCHECK --interval=30s --timeout=8s --start-period=30s --start-interval=2s --retries=3 \
    CMD ["dotnet", "MatTransform.Web.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "MatTransform.Web.dll"]
