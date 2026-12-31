FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source
COPY global.json ./
COPY src/Directory.Build.props src/
COPY src/Services/Identity/RevolutReplica.Identity.Api/RevolutReplica.Identity.Api.csproj src/Services/Identity/RevolutReplica.Identity.Api/
RUN dotnet restore src/Services/Identity/RevolutReplica.Identity.Api/RevolutReplica.Identity.Api.csproj
COPY src/Services/Identity/RevolutReplica.Identity.Api/ src/Services/Identity/RevolutReplica.Identity.Api/
RUN dotnet publish src/Services/Identity/RevolutReplica.Identity.Api/RevolutReplica.Identity.Api.csproj -c Release --no-restore -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /publish .
RUN mkdir -p /app/keys && chown "$APP_UID" /app/keys
USER $APP_UID
EXPOSE 8080 8443
ENTRYPOINT ["dotnet", "RevolutReplica.Identity.Api.dll"]
