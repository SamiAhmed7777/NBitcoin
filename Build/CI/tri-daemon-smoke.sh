#!/usr/bin/env bash
set -euo pipefail

# Fork-only integration lab; no public-chain access. The artifact is downloaded
# and its published checksum verified before the network namespace is created.
if [[ "$#" -gt 0 && "$1" == "--inner" ]]; then
    lab="$2"
    daemon="$3"
    libs="$4"
    dotnet="$5"
    export TRI_LAB_RPC=http://127.0.0.1:32415/
    export TRI_LAB_PASSWORD
    TRI_LAB_PASSWORD=$(openssl rand -hex 24)
    mkdir -m 700 "$lab/data"
    printf 'rpcuser=fixture\nrpcpassword=%s\n' "$TRI_LAB_PASSWORD" > "$lab/data/triangles.conf"
    chmod 600 "$lab/data/triangles.conf"
    LD_LIBRARY_PATH="$libs" "$daemon" -datadir="$lab/data" -server=1 -daemon=0 \
        -rpcbind=127.0.0.1 -rpcport=32415 -notor=1 -recovery-mode=1 -i2p=0 \
        -listen=0 -upnp=0 -nobootstrap=1 -snapshot=0 -staking=0 -keypool=20 \
        -addressindex=1 -txindex=1 -connect=127.0.0.1:1 -noseedurl=1 \
        -onionseed=0 -dnsseed=0 > "$lab/daemon.log" 2>&1 &
    pid=$!
    trap 'kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true' EXIT
    ready=0
    for _ in $(seq 1 90); do
        if ! kill -0 "$pid" 2>/dev/null; then
            tail -n 60 "$lab/daemon.log"; exit 1
        fi
        if curl --silent --fail --max-time 2 --user "fixture:$TRI_LAB_PASSWORD" \
            -H 'Content-Type: application/json' \
            --data '{"jsonrpc":"1.0","id":"ready","method":"getblockcount","params":[]}' \
            "$TRI_LAB_RPC" | python3 -c 'import json,sys; r=json.load(sys.stdin); assert r["error"] is None and r["result"] == 0' 2>/dev/null; then
            ready=1; break
        fi
        sleep 1
    done
    if [[ "$ready" != 1 ]]; then tail -n 60 "$lab/daemon.log"; exit 1; fi
    echo "Isolated classic daemon is ready at height zero; checking native SDK interoperability."
    "$dotnet" test ./NBitcoin.Tests/NBitcoin.Tests.csproj --no-build --no-restore \
        -c Release -f net10.0 -v n --filter 'TRIIsolatedDaemon=TRIIsolatedDaemon'
    exit
fi

# Invocation after the normal test project has already been built.
lab=$(mktemp -d)
trap 'rm -rf "$lab"' EXIT
url=https://github.com/SamiAhmed7777/triangles_v5/releases/download/v6.2.6.8/cryptographic-triangles-daemon_6.2.6.8_amd64.deb
curl --fail --location --retry 2 --max-time 180 "$url" -o "$lab/daemon.deb"
echo "cb1bd465350406071aad6e4a16f74d16a95d59b3bf030ec9669596ca3a8e46fc  $lab/daemon.deb" | sha256sum -c -
dpkg-deb --extract "$lab/daemon.deb" "$lab/package"
daemon=$(find "$lab/package" -type f -name trianglesd -executable -print -quit)
test -n "$daemon"
libs=$(find "$lab/package" -type f -name '*.so*' -printf '%h\n' | sort -u | paste -sd: -)
script=$(realpath "$0")
dotnet=$(command -v dotnet)
# No non-loopback interfaces exist inside the namespace. Drop the root identity
# before running the daemon and test, and retain the runner's working directory.
sudo unshare --net -- bash -c 'set -e; ip link set lo up; ip -brief link; exec runuser -u "$1" -- bash "$2" --inner "$3" "$4" "$5" "$6"' \
    bash "$(id -un)" "$script" "$lab" "$daemon" "$libs" "$dotnet"
