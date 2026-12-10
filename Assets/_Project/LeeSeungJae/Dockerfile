FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Server~/Gateway/Gateway.csproj ./
RUN dotnet restore Gateway.csproj
COPY Server~/Gateway/*.cs Server~/Gateway/appsettings.json ./
RUN dotnet publish Gateway.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out/ ./
USER app
EXPOSE 10000
ENTRYPOINT ["dotnet", "Gateway.dll"]
