# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first: this layer is cached until a project file changes.
COPY global.json ./
COPY BlogAPI/BlogAPI.csproj BlogAPI/
COPY BlogAPI.Core/BlogAPI.Core.csproj BlogAPI.Core/
COPY BlogAPI.Data/BlogAPI.Data.csproj BlogAPI.Data/
COPY BlogAPI.Entity/BlogAPI.Entity.csproj BlogAPI.Entity/
COPY BlogAPI.Service/BlogAPI.Service.csproj BlogAPI.Service/
RUN dotnet restore BlogAPI/BlogAPI.csproj

COPY . .
RUN dotnet publish BlogAPI/BlogAPI.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- migrate ----------
# One-shot job that applies the EF Core migrations (the API does not do this itself):
#   docker build --target migrate -t blogapi-migrate .
#   docker run --rm -e ConnectionStrings__DefaultConnection="..." blogapi-migrate
FROM build AS migrate
RUN dotnet tool install --global dotnet-ef --version "8.0.*"
ENV PATH="${PATH}:/root/.dotnet/tools"
ENTRYPOINT ["dotnet", "ef", "database", "update", "--project", "BlogAPI.Data", "--startup-project", "BlogAPI"]

# ---------- runtime (default target) ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Uploaded images are written here; mount a volume on it so they survive container re-creation.
RUN mkdir -p wwwroot/images && chown -R "$APP_UID" wwwroot
COPY --from=build --chown=$APP_UID /app/publish .

USER $APP_UID
# .NET 8 images listen on 8080 (ASPNETCORE_HTTP_PORTS) and run as a non-root user.
EXPOSE 8080
ENTRYPOINT ["dotnet", "BlogAPI.dll"]
