# Build Stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /source

# Copy solution and projects
COPY IndustrialEdgeGateway.sln .
COPY IndustrialEdgeGateway.Domain/IndustrialEdgeGateway.Domain.csproj IndustrialEdgeGateway.Domain/
COPY IndustrialEdgeGateway.Application/IndustrialEdgeGateway.Application.csproj IndustrialEdgeGateway.Application/
COPY IndustrialEdgeGateway.Infrastructure/IndustrialEdgeGateway.Infrastructure.csproj IndustrialEdgeGateway.Infrastructure/
COPY IndustrialEdgeGateway.Worker/IndustrialEdgeGateway.Worker.csproj IndustrialEdgeGateway.Worker/

# Restore dependencies
RUN dotnet restore

# Copy everything else and build
COPY . .
WORKDIR /source/IndustrialEdgeGateway.Worker
RUN dotnet publish -c Release -o /app

# Runtime Stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .

# Create logs directory
RUN mkdir logs

ENTRYPOINT ["dotnet", "IndustrialEdgeGateway.Worker.dll"]
