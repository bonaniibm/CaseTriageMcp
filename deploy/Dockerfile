# ---- build stage ----
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/CaseTriage.McpServer/CaseTriage.McpServer.csproj CaseTriage.McpServer/
RUN dotnet restore CaseTriage.McpServer/CaseTriage.McpServer.csproj
COPY src/CaseTriage.McpServer/ CaseTriage.McpServer/
RUN dotnet publish CaseTriage.McpServer/CaseTriage.McpServer.csproj -c Release -o /app --no-restore

# ---- runtime stage ----
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
# Container Apps sets PORT; bind Kestrel to it (default 8080).
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# Run as the built-in non-root user for least privilege.
USER $APP_UID
COPY --from=build /app .
ENTRYPOINT ["dotnet", "CaseTriage.McpServer.dll"]
