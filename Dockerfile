# syntax=docker/dockerfile:1
# 빌드 전용 SDK입니다. global.json의 .NET 10 SDK 요구사항을 만족해야 합니다.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore from the project files only, so a source change keeps the cached package layer. A project missing from this list is
# still restored by the build below, only without the cache
COPY global.json nuget.config Directory.Build.props Directory.Build.targets QuroErp.slnx ./
COPY build/ build/
COPY src/QuroERP.Database/QuroERP.Database.csproj src/QuroERP.Database/
COPY src/QuroErp.Api/QuroErp.Api.csproj src/QuroErp.Api/
COPY src/QuroErp.Application/QuroErp.Application.csproj src/QuroErp.Application/
COPY src/QuroErp.Contracts/QuroErp.Contracts.csproj src/QuroErp.Contracts/
COPY src/QuroErp.Domain/QuroErp.Domain.csproj src/QuroErp.Domain/
COPY src/QuroErp.Infrastructure/QuroErp.Infrastructure.csproj src/QuroErp.Infrastructure/
COPY src/QuroErp.Validation/QuroErp.Validation.csproj src/QuroErp.Validation/
COPY src/QuroErp.Web/QuroErp.Web.csproj src/QuroErp.Web/
COPY tests/QuroERP.Database.Tests/QuroERP.Database.Tests.csproj tests/QuroERP.Database.Tests/
COPY tests/QuroErp.Api.Tests/QuroErp.Api.Tests.csproj tests/QuroErp.Api.Tests/
COPY tests/QuroErp.Application.Tests/QuroErp.Application.Tests.csproj tests/QuroErp.Application.Tests/
COPY tests/QuroErp.Domain.Tests/QuroErp.Domain.Tests.csproj tests/QuroErp.Domain.Tests/
COPY tests/QuroErp.Infrastructure.Tests/QuroErp.Infrastructure.Tests.csproj tests/QuroErp.Infrastructure.Tests/
COPY tests/QuroErp.Validation.Tests/QuroErp.Validation.Tests.csproj tests/QuroErp.Validation.Tests/
COPY tests/QuroErp.Web.Tests/QuroErp.Web.Tests.csproj tests/QuroErp.Web.Tests/
RUN dotnet restore QuroErp.slnx -p:ContinuousIntegrationBuild=true
# .dockerignore로 비밀 파일, Git 이력, 로컬 빌드 결과를 제외합니다.
COPY . .
RUN dotnet build QuroErp.slnx -c Release -warnaserror -p:ContinuousIntegrationBuild=true

# 선택적으로 컨테이너에서 테스트할 때 쓰는 단계입니다. 배포 워크플로는 기존 CI를 먼저 실행합니다.
FROM build AS tests
ENTRYPOINT ["dotnet", "test", "QuroErp.slnx", "-c", "Release", "--no-build", "--no-restore"]

# 호스트 세 개의 배포 파일을 분리합니다. SDK/소스 전체를 최종 이미지에 넣지 않습니다.
FROM build AS publish
RUN dotnet publish src/QuroErp.Api/QuroErp.Api.csproj -c Release --no-restore -o /out/api /p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
    && dotnet publish src/QuroErp.Web/QuroErp.Web.csproj -c Release --no-restore -o /out/web /p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
    && dotnet publish src/QuroERP.Database/QuroERP.Database.csproj -c Release --no-restore -o /out/migrate /p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
    && find /out/api/.playwright/node -type f -name node -exec chmod +x {} +

# API/Web 공통 런타임입니다. curl은 상태 검사, app 계정은 비루트 실행에 사용합니다.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS web-runtime
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R app:app /home/app/.aspnet
WORKDIR /app
# dev 서버에서도 상세 오류/샘플 화면 노출을 막기 위해 Production으로 실행합니다.
ENV ASPNETCORE_ENVIRONMENT=Production
USER app

# API는 Compose 내부 HTTP 8080으로 통신합니다.
FROM web-runtime AS api
# PDF printing (reports.md "배포"): headless Chromium and its system libraries, installed with the Playwright driver that
# ships in the publish output, so the image needs no PowerShell. The health check at /health starts it.
# Only the driver is copied first: while the Playwright version stays the same, the Chromium layer is reused on a code change
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
COPY --from=publish /out/api/.playwright ./.playwright
USER root
RUN node="$(find .playwright/node -type f -name node | head -n 1)" \
    && "$node" .playwright/package/cli.js install --with-deps --only-shell chromium \
    && chmod -R a+rX /ms-playwright \
    && rm -rf /var/lib/apt/lists/*
USER app
COPY --from=publish /out/api .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "QuroErp.Api.dll"]

# Development Compose configures DevelopmentHttp and HTTP port 80.
FROM web-runtime AS web
COPY --from=publish /out/web .
EXPOSE 80
ENTRYPOINT ["dotnet", "QuroErp.Web.dll"]

# 마이그레이션은 일회성 콘솔이며 ASP.NET 런타임이 필요하지 않습니다.
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS migrate
WORKDIR /app
COPY --from=publish /out/migrate .
USER app
ENTRYPOINT ["dotnet", "QuroERP.Database.dll"]
