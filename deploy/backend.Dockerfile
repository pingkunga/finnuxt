# Build context: ../backend
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first so the restore layer is cached until a csproj changes.
COPY PortfolioTracker.slnx ./
COPY src/PortfolioTracker.Domain/*.csproj src/PortfolioTracker.Domain/
COPY src/PortfolioTracker.Application/*.csproj src/PortfolioTracker.Application/
COPY src/PortfolioTracker.Infrastructure/*.csproj src/PortfolioTracker.Infrastructure/
COPY src/PortfolioTracker.QuantRef/*.csproj src/PortfolioTracker.QuantRef/
COPY src/PortfolioTracker.Api/*.csproj src/PortfolioTracker.Api/
RUN dotnet restore src/PortfolioTracker.Api/PortfolioTracker.Api.csproj

COPY src/ src/
RUN dotnet publish src/PortfolioTracker.Api/PortfolioTracker.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PortfolioTracker.Api.dll"]
