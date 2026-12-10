FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS build
WORKDIR /src
COPY global.json ./
COPY src/ECafe.AlertRelay/ src/ECafe.AlertRelay/
RUN dotnet restore src/ECafe.AlertRelay/ECafe.AlertRelay.csproj -p:NuGetAudit=true -p:NuGetAuditMode=all -warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905
RUN dotnet publish src/ECafe.AlertRelay/ECafe.AlertRelay.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble
WORKDIR /app
COPY --from=build /app ./
ENV ECAFE_ALERT_CONFIG=/run/secrets/relay.json
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "ECafe.AlertRelay.dll"]
