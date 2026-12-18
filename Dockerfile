# --- сборка ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY FileShare.sln ./
COPY src/FileShare.Api/FileShare.Api.csproj src/FileShare.Api/
COPY src/FileShare.Tests/FileShare.Tests.csproj src/FileShare.Tests/
RUN dotnet restore
COPY . .
RUN dotnet publish src/FileShare.Api/FileShare.Api.csproj -c Release -o /app/publish --no-restore

# --- запуск ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
RUN mkdir -p /app/data /app/uploads /app/logs
ENV ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__Default="Data Source=/app/data/fileshare.db" \
    Storage__RootPath=/app/uploads
VOLUME ["/app/data", "/app/uploads", "/app/logs"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "FileShare.Api.dll"]
