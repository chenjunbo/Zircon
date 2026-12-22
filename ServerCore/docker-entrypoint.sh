#!/bin/sh
# Prepares the data volume, writes a container-ready Server.ini on first start, then runs the server in the foreground.
# docker stop sends SIGTERM: the server saves and exits (allow it enough time, e.g. stop_grace_period: 60s).
set -e
cd /zircon
DATA=/zircon/data

if ! touch "$DATA/.write-test" 2>/dev/null; then
    echo "The data volume ($DATA) is not writable by uid $(id -u). On the host run: chown -R $(id -u):$(id -g) <data folder>" >&2
    exit 1
fi
rm -f "$DATA/.write-test"
mkdir -p "$DATA/Database" "$DATA/Backup" "$DATA/Config" "$DATA/Errors" "$DATA/Translations"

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

if [ -z "$(ls -A /zircon/Map 2>/dev/null)" ]; then
    echo "Warning: /zircon/Map is empty; mount the server map files there." >&2
fi
if [ ! -f "$DATA/Database/System.db" ]; then
    echo "Warning: $DATA/Database/System.db is missing; copy your game database there." >&2
fi

exec dotnet ServerCore.dll "$@"
