# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

RUN apt-get update && apt-get install -y --no-install-recommends cmake gcc libc6-dev make

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_NOLOGO=1

COPY . .

RUN dotnet build Era.sln --configuration Release \
    && chmod +x scripts/package.sh \
    && bash scripts/package.sh /opt/era --configuration Release

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /workspace

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ERA_HOME=/opt/era \
    ERA_EDK_DIR=/opt/era/edk \
    ERA_STDLIB_DIR=/opt/era/stdlib \
    PATH="/opt/era:${PATH}"

COPY --from=build /opt/era /opt/era

RUN chmod +x /opt/era/era /opt/era/erac \
    && test -x /opt/era/bin/era-c \
    && test "$(era --version)" = "era 0.3.0" \
    && test "$(erac --version)" = "erac 0.3.0"

ENTRYPOINT ["era"]
CMD ["--help"]
