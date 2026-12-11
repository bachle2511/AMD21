FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY PollSurvey.Api/PollSurvey.Api.csproj PollSurvey.Api/
RUN dotnet restore PollSurvey.Api/PollSurvey.Api.csproj
COPY PollSurvey.Api/ PollSurvey.Api/
RUN dotnet publish PollSurvey.Api/PollSurvey.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY rds-ca/*.crt /usr/local/share/ca-certificates/aws-rds/
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl \
    && update-ca-certificates \
    && rm -rf /var/lib/apt/lists/*
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Development
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "PollSurvey.Api.dll"]
HEALTHCHECK --interval=10s --timeout=5s --start-period=60s --retries=12 CMD curl -fsS http://localhost:8080/health/ready || exit 1\n