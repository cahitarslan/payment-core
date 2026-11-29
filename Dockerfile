# The API, with the demo page in wwwroot. Build context is the repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/PaymentCore.Domain/PaymentCore.Domain.csproj src/PaymentCore.Domain/
COPY src/PaymentCore.Infrastructure/PaymentCore.Infrastructure.csproj src/PaymentCore.Infrastructure/
COPY src/PaymentCore.Api/PaymentCore.Api.csproj src/PaymentCore.Api/
RUN dotnet restore src/PaymentCore.Api/PaymentCore.Api.csproj
COPY src/ src/
RUN dotnet publish src/PaymentCore.Api/PaymentCore.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_gcServer=0
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PaymentCore.Api.dll"]
