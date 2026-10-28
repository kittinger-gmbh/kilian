# syntax=docker/dockerfile:1

FROM docker.io/library/node:25 AS spa
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
# Declared after npm ci so a new version does not invalidate the dependency layer.
ARG RELEASE_VERSION=dev
RUN RELEASE_VERSION=$RELEASE_VERSION npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src/backend
COPY backend/ ./
RUN dotnet restore src/Kilian.Api/Kilian.Api.csproj
ARG RELEASE_VERSION=dev
# The env var makes any openapi.json produced here carry the real version; InformationalVersion only labels the assembly.
RUN RELEASE_VERSION=$RELEASE_VERSION dotnet publish src/Kilian.Api/Kilian.Api.csproj -c Release --no-restore -p:InformationalVersion=$RELEASE_VERSION -o /out
COPY --from=spa /src/frontend/dist/ /out/wwwroot/

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
ARG RELEASE_VERSION=dev
ENV RELEASE_VERSION=${RELEASE_VERSION} \
    ASPNETCORE_URLS=http://+:8080
WORKDIR /app
COPY --from=api /out/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kilian.Api.dll"]
