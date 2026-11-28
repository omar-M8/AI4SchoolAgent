#!/usr/bin/env bash
# Usage: ./deploy.sh <globally-unique-app-name> [region] [sku]
set -euo pipefail
cd "$(dirname "$0")"
APP=${1:?app name required}; REGION=${2:-canadacentral}; SKU=${3:-F1}
RG="$APP-rg"; OUT=$(mktemp -d); trap 'rm -rf "$OUT"' EXIT
umask 077

dotnet publish -c Release -r linux-x64 --self-contained false -o "$OUT/pub"
(cd "$OUT/pub" && rm -f ./*.sqlite* && zip -qr "$OUT/app.zip" .)

az group show -n "$RG" -o none 2>/dev/null || az group create -n "$RG" -l "$REGION" -o none
az appservice plan create -g "$RG" -n "$APP-plan" -l "$REGION" --is-linux --sku "$SKU" -o none
az webapp create -g "$RG" -p "$APP-plan" -n "$APP" --runtime "DOTNETCORE:10.0" --https-only true -o none

# The PAT goes from user secrets to app settings through a private file; it is never printed.
dotnet user-secrets list --json | python3 -c '
import sys,json,re
s=re.sub(r"(?m)^//(BEGIN|END).*$","",sys.stdin.read())
json.dump([{"name":"GitHub__Token","value":json.loads(s)["GitHub:Token"]},
 {"name":"ConnectionStrings__DefaultConnection","value":"DataSource=/tmp/school-db.sqlite;Cache=Shared;"},
 {"name":"ASPNETCORE_FORWARDEDHEADERS_ENABLED","value":"true"},
 {"name":"SCM_DO_BUILD_DURING_DEPLOYMENT","value":"false"}],open(sys.argv[1],"w"))' "$OUT/settings.json"
az webapp config appsettings set -g "$RG" -n "$APP" --settings @"$OUT/settings.json" -o none
# chmod: zip deploy can drop the executable bit on the Copilot runtime.
az webapp config set -g "$RG" -n "$APP" --web-sockets-enabled true -o none \
  --startup-file "chmod -R +x /home/site/wwwroot/runtimes; dotnet /home/site/wwwroot/AI4SchoolAgent.dll"
az webapp deploy -g "$RG" -n "$APP" --src-path "$OUT/app.zip" --type zip --timeout 900000
echo "https://$(az webapp show -g "$RG" -n "$APP" --query defaultHostName -o tsv)"
