FROM mcr.microsoft.com/dotnet/sdk:9.0@sha256:1dfdb27e9c2c345cb598925ccf6b13719ecfebea8467bd4745c23a3c108cdf84 AS build
WORKDIR /src
COPY HOAManagementCompany/HOAManagementCompany.csproj HOAManagementCompany/
RUN dotnet restore HOAManagementCompany/HOAManagementCompany.csproj
COPY HOAManagementCompany/ ./HOAManagementCompany/
WORKDIR /src/HOAManagementCompany
RUN dotnet publish HOAManagementCompany.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0@sha256:22db800f670f4c21327f463df2a0bc8f0947b44f58c13e582ab4ed7e34310f3e AS final
# Pull Debian security fixes newer than the base image (e.g. pcre2, perl CVEs flagged by the
# Trivy image scan) without waiting for Microsoft to republish aspnet:9.0.
RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
COPY --from=build /app/publish .
# 021-E FR-E8: run as the image's built-in non-root `app` user (UID $APP_UID), not root.
USER $APP_UID
ENTRYPOINT ["dotnet", "HOAManagementCompany.dll"]
