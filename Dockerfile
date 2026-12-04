# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ShortLinkAnalytics/ShortLinkAnalytics.csproj src/ShortLinkAnalytics/
RUN dotnet restore src/ShortLinkAnalytics/ShortLinkAnalytics.csproj
COPY src/ShortLinkAnalytics/ src/ShortLinkAnalytics/
RUN dotnet publish src/ShortLinkAnalytics/ShortLinkAnalytics.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 10000
ENV ASPNETCORE_URLS=http://+:10000
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ShortLinkAnalytics.dll"]
