# syntax=docker/dockerfile:1

# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore first (cached unless the project file changes).
COPY global.json EcommerceMiddleware.csproj ./
RUN dotnet restore EcommerceMiddleware.csproj

COPY . .
RUN dotnet publish EcommerceMiddleware.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# Writable directories for the non-root app user (uid 1654): Data Protection keys and profile photos.
RUN mkdir -p /state/keys /state/uploads

# ---- runtime ----
# Chiseled Ubuntu: no shell, no package manager, runs as non-root 'app' (uid 1654) by default.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
COPY --from=build /app .
COPY --from=build --chown=1654:1654 /state/keys /keys
COPY --from=build --chown=1654:1654 /state/uploads /uploads

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0 \
    DataProtection__KeysPath=/keys \
    Storage__UploadsPath=/uploads
EXPOSE 8080
USER 1654
ENTRYPOINT ["dotnet", "EcommerceMiddleware.dll"]
