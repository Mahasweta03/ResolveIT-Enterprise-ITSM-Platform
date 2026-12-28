FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
# Packages are downloaded again only when a project file changes.
COPY src/ResolveIT.Domain/ResolveIT.Domain.csproj src/ResolveIT.Domain/
COPY src/ResolveIT.Application/ResolveIT.Application.csproj src/ResolveIT.Application/
COPY src/ResolveIT.Infrastructure/ResolveIT.Infrastructure.csproj src/ResolveIT.Infrastructure/
COPY src/ResolveIT.Api/ResolveIT.Api.csproj src/ResolveIT.Api/
RUN dotnet restore src/ResolveIT.Api/ResolveIT.Api.csproj
COPY src src
RUN dotnet publish src/ResolveIT.Api/ResolveIT.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
# New volumes take over the owner of these folders. The keys sign links for account setup and password reset.
RUN mkdir -p /data/documents /home/app/.aspnet/DataProtection-Keys && chown -R app:app /data/documents /home/app
USER app
EXPOSE 8080
# The image has no curl or wget, so bash makes the request.
HEALTHCHECK --interval=10s --timeout=5s --start-period=180s --retries=6 CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/ready HTTP/1.0\\r\\n\\r\\n' >&3 && grep -q '200 OK' <&3"]
ENTRYPOINT ["dotnet", "ResolveIT.Api.dll"]
