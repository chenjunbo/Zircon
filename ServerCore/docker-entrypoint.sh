#!/bin/sh
# Prepares the data volume, writes a container-ready Server.ini on first start, then runs the server in the foreground.
# docker stop sends SIGTERM: the server saves and exits (allow it enough time, e.g. stop_grace_period: 60s).
#
# Server update from the web admin (ServerUpdater): the new version is downloaded into data/Updates/next and the server
# exits; Docker's restart policy (restart: unless-stopped) starts the container again and this script installs it into
# data/app (in the volume, so a recreated container keeps it) and runs it from there. A newer image wins over data/app.
# ZIRCON_ROOT and ZIRCON_DRY_RUN are for testing this script outside a container.
set -e
ROOT=${ZIRCON_ROOT:-/zircon}
cd "$ROOT"
DATA=$ROOT/data

if ! touch "$DATA/.write-test" 2>/dev/null; then
    echo "The data volume ($DATA) is not writable by uid $(id -u). On the host run: chown -R $(id -u):$(id -g) <data folder>" >&2
    exit 1
fi
rm -f "$DATA/.write-test"
mkdir -p "$DATA/Database" "$DATA/Backup" "$DATA/Config" "$DATA/Errors" "$DATA/Translations" "$DATA/Logs" "$DATA/Updates"

if [ ! -s "$DATA/Server.ini" ]; then
    # Inside a container the server must listen on all interfaces; publish only the ports you need.
    {
        printf '[Network]\r\nIPAddress=0.0.0.0\r\n'
        printf '[System]\r\nMapPath=./Map/\r\n'
        if [ -n "$ZIRCON_MASTER_PASSWORD" ]; then printf 'MasterPassword=%s\r\n' "$ZIRCON_MASTER_PASSWORD"; fi
        printf '[WebAdmin]\r\nEnableWebAdmin=True\r\nWebAdminBindAddress=0.0.0.0\r\nWebAdminPort=7080\r\n'
    } > "$DATA/Server.ini"
    echo "Created $DATA/Server.ini for the container (listen on 0.0.0.0)."
fi

if [ -z "$(ls -A "$ROOT/Map" 2>/dev/null)" ]; then
    echo "Warning: $ROOT/Map is empty; mount the server map files there." >&2
fi
if [ ! -f "$DATA/Database/System.db" ]; then
    echo "Warning: $DATA/Database/System.db is missing; copy your game database there." >&2
fi

# The version of a program folder: ServerVersion.txt (written by the image build and by updates), else the program's time.
version_of() {
    if [ -s "$1/ServerVersion.txt" ]; then tr -d ' \r\n' < "$1/ServerVersion.txt"
    else date -u -r "$1/ServerCore.dll" +%Y.%m.%d.%H%M 2>/dev/null || echo 0; fi
}
# True when version $1 is newer than $2 (dotted numbers, compared part by part).
newer() {
    [ "$1" != "$2" ] && [ "$(printf '%s\n%s\n' "$1" "$2" | sort -t. -k1,1n -k2,2n -k3,3n -k4,4n | tail -n 1)" = "$1" ]
}

APP=$DATA/app
NEXT=$DATA/Updates/next

# Settings files that versions before 2026-12-29 kept beside the program: into data/Config, before that folder is replaced.
for dir in "$APP" "$ROOT"; do
    for f in Activities.json Announcements.json BlockedDevices.txt DailyKnowItAll.json IpBlocks.json MapSpawns.json SkillUpgrade.json; do
        if [ -f "$dir/$f" ] && [ ! -e "$DATA/Config/$f" ]; then cp "$dir/$f" "$DATA/Config/$f" && echo "Kept $dir/$f in $DATA/Config."; fi
    done
done
if [ -f "$NEXT/ServerCore.dll" ]; then
    FROM=$ROOT; [ -f "$APP/ServerCore.dll" ] && FROM=$APP
    rm -rf "$DATA/app.new"
    cp -R "$NEXT" "$DATA/app.new"
    for plugin in "$FROM"/Plugin.*.dll; do # plugins are not in an update: keep the ones in use
        [ -f "$plugin" ] && cp "$plugin" "$DATA/app.new/"
    done
    rm -rf "$APP"
    mv "$DATA/app.new" "$APP"
    rm -rf "$NEXT"
    echo "Installed server update $(version_of "$APP") into $APP."
fi

RUN=$ROOT
if [ -f "$APP/ServerCore.dll" ]; then
    IMAGE_VERSION=$(version_of "$ROOT"); APP_VERSION=$(version_of "$APP")
    if newer "$IMAGE_VERSION" "$APP_VERSION"; then
        echo "The image ($IMAGE_VERSION) is newer than the update in $APP ($APP_VERSION): running the image."
        rm -rf "$APP"
    else
        RUN=$APP
        # The server looks for its data next to its program files: the same links as in the image.
        for d in Database Backup Config Errors Translations Logs Updates; do
            [ -e "$APP/$d" ] || ln -s "$DATA/$d" "$APP/$d"
        done
        for f in Server.ini Logs.txt "Chat Logs.txt" Errors.txt; do
            [ -e "$DATA/$f" ] || : > "$DATA/$f"
            [ -e "$APP/$f" ] || [ -L "$APP/$f" ] || ln -s "$DATA/$f" "$APP/$f"
        done
        [ -e "$APP/Map" ] || ln -s "$ROOT/Map" "$APP/Map"
        echo "Running server update $APP_VERSION from $APP (image $IMAGE_VERSION)."
    fi
fi

cd "$RUN"
if [ -n "$ZIRCON_DRY_RUN" ]; then echo "RUN $RUN/ServerCore.dll"; exit 0; fi
exec dotnet "$RUN/ServerCore.dll" "$@"
