FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files and restore dependencies
COPY Directory.Build.props Directory.Packages.props ./
COPY PayGuard.slnx ./
COPY src/PayGuard.Shared/PayGuard.Shared.csproj src/PayGuard.Shared/
COPY src/PayGuard.Identity/PayGuard.Identity.csproj src/PayGuard.Identity/
COPY src/PayGuard.Escrow/PayGuard.Escrow.csproj src/PayGuard.Escrow/
COPY src/PayGuard.KYC/PayGuard.KYC.csproj src/PayGuard.KYC/
COPY src/PayGuard.Dispute/PayGuard.Dispute.csproj src/PayGuard.Dispute/
COPY src/PayGuard.Admin/PayGuard.Admin.csproj src/PayGuard.Admin/
COPY src/PayGuard.Payments/PayGuard.Payments.csproj src/PayGuard.Payments/
COPY src/PayGuard.Notifications/PayGuard.Notifications.csproj src/PayGuard.Notifications/
COPY src/PayGuard.Web/PayGuard.Web.csproj src/PayGuard.Web/
COPY src/FSharp/PayGuard.EscrowEngine/PayGuard.EscrowEngine.fsproj src/FSharp/PayGuard.EscrowEngine/
COPY src/FSharp/PayGuard.Fraud/PayGuard.Fraud.fsproj src/FSharp/PayGuard.Fraud/
RUN dotnet restore src/PayGuard.Web/PayGuard.Web.csproj

# Copy all source files and build
COPY . .
RUN dotnet publish src/PayGuard.Web/PayGuard.Web.csproj -c Release -o /app \
    --no-restore

# Runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Install curl for health checks
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .
COPY database/prod-ca-2021.crt ./prod-ca-2021.crt

RUN useradd -r -s /bin/false payguard && chown -R payguard:payguard /app

EXPOSE 8080

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

USER payguard

ENTRYPOINT ["dotnet", "PayGuard.Web.dll"]
