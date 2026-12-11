FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Shop.Contracts/Shop.Contracts.csproj src/Shop.Contracts/
COPY src/Shop.Infrastructure/Shop.Infrastructure.csproj src/Shop.Infrastructure/
COPY src/Services/Shop.Invoice/Shop.Invoice.csproj src/Services/Shop.Invoice/
RUN dotnet restore src/Services/Shop.Invoice/Shop.Invoice.csproj

COPY src/Shop.Contracts/ src/Shop.Contracts/
COPY src/Shop.Infrastructure/ src/Shop.Infrastructure/
COPY src/Services/Shop.Invoice/ src/Services/Shop.Invoice/
RUN dotnet publish src/Services/Shop.Invoice/Shop.Invoice.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Shop.Invoice.dll"]
