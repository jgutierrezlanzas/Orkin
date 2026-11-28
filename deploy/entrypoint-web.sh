#!/usr/bin/env bash
set -euo pipefail

# La URL de la API vive en wwwroot/appsettings.json y se compila dentro del
# WASM. Parchearla al arrancar permite usar la MISMA imagen en staging y en
# producción: solo cambia API_URL del ENV_FILE, sin recompilar el cliente.
API_URL="${API_URL:-}"
if [[ -n "$API_URL" ]]; then
    configuracion="/app/wwwroot/appsettings.json"
    if [[ ! -f "$configuracion" ]]; then
        echo "No se encontró $configuracion; no se puede inyectar API_URL." >&2
        exit 1
    fi

    # Escapar los caracteres que tienen significado dentro del replace de sed.
    valor="${API_URL//\\/\\\\}"
    valor="${valor//&/\\&}"
    valor="${valor//|/\\|}"

    sed -i -E "s|\"ApiUrl\"[[:space:]]*:[[:space:]]*\"[^\"]*\"|\"ApiUrl\": \"${valor}\"|" "$configuracion"
fi

exec dotnet Orkin.Cotizador.UI.Web.dll "$@"
