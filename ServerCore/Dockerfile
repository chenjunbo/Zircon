# Zircon game server (ServerCore: console server + web admin) for Linux containers.
# Build from the repository root:   docker build -f ServerCore/Dockerfile -t zircon-server .
# See docker/docker-compose.yml and docs/DOCKER_zh.md for running it.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY LibraryCore/ LibraryCore/
COPY ServerLibrary/ ServerLibrary/
COPY PluginCore/ PluginCore/
COPY ServerCore/ ServerCore/
RUN dotnet publish ServerCore/ServerCore.csproj -c Release -o /out --nologo
# The version the web admin shows and compares updates with (ServerUpdater).
RUN date -u +%Y.%m.%d.%H%M > /out/ServerVersion.txt

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /zircon
COPY --from=build /out/ ./
COPY ServerCore/docker-entrypoint.sh /usr/local/bin/docker-entrypoint.sh

# Everything the server writes and must keep lives in the /zircon/data volume; the server itself looks for these next to
# its program files, so they are links into the volume. Maps are a separate (read-only) volume at /zircon/Map.
RUN chmod +x /usr/local/bin/docker-entrypoint.sh \
 && mkdir -p data Map \
 && for d in Database Backup Config Errors Translations Logs Updates; do ln -s data/$d $d; done \
 && for f in Server.ini Logs.txt "Chat Logs.txt" Errors.txt; do ln -s "data/$f" "$f"; done \
 && chown -R $APP_UID:$APP_UID /zircon

USER $APP_UID
# 7000 game, 3000 user count, 7080 web admin
EXPOSE 7000 3000 7080
VOLUME ["/zircon/data", "/zircon/Map"]
ENTRYPOINT ["docker-entrypoint.sh"]
