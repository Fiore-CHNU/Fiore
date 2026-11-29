# Fiore API container image (used for the Render staging service).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /source

COPY global.json ./
COPY src/Fiore.ServiceDefaults/Fiore.ServiceDefaults.csproj src/Fiore.ServiceDefaults/
COPY src/Fiore.Api/Fiore.Api.csproj src/Fiore.Api/
RUN dotnet restore src/Fiore.Api/Fiore.Api.csproj

COPY src/Fiore.ServiceDefaults/ src/Fiore.ServiceDefaults/
COPY src/Fiore.Api/ src/Fiore.Api/
RUN dotnet publish src/Fiore.Api/Fiore.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Fiore.Api.dll"]
