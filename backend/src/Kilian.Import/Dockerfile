# syntax=docker/dockerfile:1
# Legacy data import tool (feature 009, research R1): one image holding a SQL Server (to restore the
# old .bak) and the self-contained import tool as entry point.
#
# Build from the repository root:
#   podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .
# Apple silicon without Rosetta (the mssql/server image is amd64 only):
#   podman build -f backend/src/Kilian.Import/Dockerfile --build-arg SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest -t kilian-import .

ARG SQL_IMAGE=mcr.microsoft.com/mssql/server:2022-latest

# The build stage always runs natively and cross-publishes for TARGETARCH (no emulation of the SDK).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src/backend
COPY backend/ ./
RUN case "${TARGETARCH:-$(dpkg --print-architecture)}" in \
      amd64) rid=linux-x64 ;; \
      arm64) rid=linux-arm64 ;; \
      *) echo "Unsupported architecture: ${TARGETARCH}" >&2; exit 1 ;; \
    esac \
 && dotnet publish src/Kilian.Import/Kilian.Import.csproj -c Release --self-contained -r "$rid" \
      -p:PublishSingleFile=true -p:OpenApiGenerateDocumentsOnBuild=false -o /out

FROM ${SQL_IMAGE}
COPY --from=build /out/kilian-import /opt/kilian-import/kilian-import
WORKDIR /import
# The image's own non-root user (uid 10001) owns /var/opt/mssql, where the embedded SQL Server keeps its files.
USER 10001
ENTRYPOINT ["/opt/kilian-import/kilian-import"]
