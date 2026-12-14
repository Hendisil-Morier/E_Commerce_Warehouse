# Stage 1: Build .NET 9 WebAPI
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY ECommerceWarehouse.sln ./
COPY src/ECommerceWarehouse.Domain/ECommerceWarehouse.Domain.csproj src/ECommerceWarehouse.Domain/
COPY src/ECommerceWarehouse.Application/ECommerceWarehouse.Application.csproj src/ECommerceWarehouse.Application/
COPY src/ECommerceWarehouse.Infrastructure/ECommerceWarehouse.Infrastructure.csproj src/ECommerceWarehouse.Infrastructure/
COPY src/ECommerceWarehouse.WebAPI/ECommerceWarehouse.WebAPI.csproj src/ECommerceWarehouse.WebAPI/

RUN dotnet restore src/ECommerceWarehouse.WebAPI/ECommerceWarehouse.WebAPI.csproj

COPY src/ src/
RUN dotnet publish src/ECommerceWarehouse.WebAPI/ECommerceWarehouse.WebAPI.csproj -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

EXPOSE 8080

ENTRYPOINT ["sh", "-c", "dotnet ECommerceWarehouse.WebAPI.dll --urls http://0.0.0.0:${PORT:-8080}"]
