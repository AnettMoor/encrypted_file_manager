# ── Build stage ──────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution and project files first so layer-caching works for restore
COPY Backend/Backend/Backend.sln ./Backend/Backend/
COPY Backend/Backend/WebApp/WebApp.csproj                                         ./Backend/Backend/WebApp/
COPY Backend/Backend/App.Application/App.Application.csproj                       ./Backend/Backend/App.Application/
COPY Backend/Backend/App.Domain/App.Domain.csproj                                 ./Backend/Backend/App.Domain/
COPY Backend/Backend/App.Infrastructure/App.Infrastructure.csproj                 ./Backend/Backend/App.Infrastructure/
COPY Backend/Backend/Base.Contracts.Domain/Base.Contracts.Domain.csproj           ./Backend/Backend/Base.Contracts.Domain/
COPY Backend/Backend/Base.Domain/Base.Domain.csproj                               ./Backend/Backend/Base.Domain/
COPY Backend/Backend/Base.Helpers/Base.Helpers.csproj                             ./Backend/Backend/Base.Helpers/
COPY Backend/Backend/Base.Infrastructure/Base.Infrastructure.csproj               ./Backend/Backend/Base.Infrastructure/
COPY Backend/Backend/Base.Infrastructure.Contracts/Base.Infrastructure.Contracts.csproj ./Backend/Backend/Base.Infrastructure.Contracts/

RUN dotnet restore Backend/Backend/Backend.sln

# Copy the rest of the source
COPY Backend/Backend/ ./Backend/Backend/

# Publish the WebApp project
RUN dotnet publish Backend/Backend/WebApp/WebApp.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# ── Runtime stage ─────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Create the uploads directory that LocalFileStorageService writes to
RUN mkdir -p /app/uploads

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080

ENTRYPOINT ["dotnet", "WebApp.dll"]
