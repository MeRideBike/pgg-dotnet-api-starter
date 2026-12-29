FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json nuget.config Directory.Build.props Directory.Packages.props LICENSE NOTICE README.md ./
COPY scripts/fetch-deps.sh ./scripts/fetch-deps.sh
RUN chmod +x ./scripts/fetch-deps.sh && ./scripts/fetch-deps.sh

COPY src/PGG.ApiStarter.Core/PGG.ApiStarter.Core.csproj src/PGG.ApiStarter.Core/
COPY src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj src/PGG.ApiStarter.Api/
RUN dotnet restore src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj

COPY src/ src/
RUN dotnet publish src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj \
    --no-restore \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /app/data && chown "$APP_UID:$APP_UID" /app/data
ENV ASPNETCORE_URLS=http://+:8080
ENV ConnectionStrings__Default="Data Source=/app/data/starter.db"

COPY --from=build /app/publish ./
USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["dotnet", "PGG.ApiStarter.Api.dll"]
