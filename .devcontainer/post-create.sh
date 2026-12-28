#!/bin/sh
set -eu

export PATH="$HOME/.dotnet/tools:$PATH"
installed_tools=$(dotnet tool list --global)
# The AppHost SDK needs the matching CLI bundle during solution restore.
if ! printf '%s\n' "$installed_tools" | grep -Eiq '^aspire\.cli[[:space:]]+13\.6\.5[[:space:]]'; then
    dotnet tool install --global Aspire.Cli --version 13.6.5 --allow-downgrade
fi
aspire setup
pwsh -NoProfile -File scripts/setup-client.ps1
dotnet restore HomeDeskGo.slnx

if ! printf '%s\n' "$installed_tools" | grep -q '^dotnet-ef[[:space:]]'; then
    dotnet tool install --global dotnet-ef --version '10.*'
fi
