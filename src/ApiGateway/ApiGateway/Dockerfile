FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ApiGateway/ApiGateway/ApiGateway.csproj src/ApiGateway/ApiGateway/
RUN dotnet restore src/ApiGateway/ApiGateway/ApiGateway.csproj
COPY src/ApiGateway/ApiGateway/ src/ApiGateway/ApiGateway/
RUN dotnet publish src/ApiGateway/ApiGateway/ApiGateway.csproj --no-restore -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8081
ENTRYPOINT ["dotnet", "ApiGateway.dll"]
