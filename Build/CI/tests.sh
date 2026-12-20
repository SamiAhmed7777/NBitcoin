#!/bin/bash
set -e

export PATH="$PATH:$HOME/.dotnet"

: "${BUILD_ARGS:=}"

export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
dotnet --info

dotnet build ./NBitcoin.Tests/NBitcoin.Tests.csproj \
             $BUILD_ARGS \
             -c Release \
             -f $Framework

# Fork-only isolated classic daemon lab; run once in the Linux native build.
if [[ "$(uname -s)" == Linux && "$BUILD_ARGS" == "/p:AdditionalDefineConstants=SECP256K1_VERIFY" ]]; then
    bash ./Build/CI/tri-daemon-smoke.sh
fi

dotnet test ./NBitcoin.Tests/NBitcoin.Tests.csproj \
            --no-build -v n -c Release \
            -f $Framework  \
            --filter "RestClient=RestClient|RPCClient=RPCClient|Protocol=Protocol|Core=Core|UnitTest=UnitTest|Altcoins=Altcoins|PropertyTest=PropertyTest" \
            -p:ParallelizeTestCollections=false  < /dev/null