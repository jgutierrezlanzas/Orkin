#!/usr/bin/env bash
# probar-correo.sh — diagnóstica Correo__* y Notificaciones__* sin imprimir secretos.
#
# Uso:
#   ./scripts/probar-correo.sh                       # staging por defecto
#   ORKIN_DIR=/var/www/prod/orkin ./scripts/probar-correo.sh
#
# Opcional:
#   sudo apt-get install -y swaks jq                 # para prueba real y para la API
#   export ORKIN_DESTINO=destinatario@ejemplo.com    # habilita el envío real con swaks
#   export ORKIN_CREDENCIAL=admin@orkin.local
#   export ORKIN_PASSWORD='...'                      # solo para consultar endpoints

set -o pipefail

BASE="${1:-${ORKIN_DIR:-/var/www/staging/orkin}}"
cd "$BASE" 2>/dev/null || { echo "No existe el directorio: $BASE" >&2; exit 1; }

if [ ! -r .env.api ]; then
  echo "No encuentro .env.api en $BASE" >&2
  exit 1
fi

# ── Lectura segura de .env.api ─────────────────────────────────────────────────
# No se usa `source`: una clave con $, # o espacios se rompería. Tampoco se
# imprime nunca Correo__Clave, Database__ConnectionString ni ORKIN_PASSWORD.
leer_env() {
  local clave="$1" linea
  linea=$(grep -m1 -E "^[[:space:]]*(export[[:space:]]+)?${clave}=" .env.api 2>/dev/null || true)
  [ -z "$linea" ] && return 0
  linea=${linea#*=}
  linea=${linea%$'\r'}
  case "$linea" in
    \"*\") linea=${linea#\"}; linea=${linea%\"} ;;
    \'*\') linea=${linea#\'}; linea=${linea%\'} ;;
  esac
  printf '%s' "$linea"
}

tiene_linea() {
  grep -q -E "^[[:space:]]*(export[[:space:]]+)?$1=" .env.api
}

es_true() {
  local v
  v=$(printf '%s' "$1" | tr -d '\r' | tr '[:upper:]' '[:lower:]')
  case "$v" in
    true|1|yes|si|sí) return 0 ;;
    *) return 1 ;;
  esac
}

es_entero() { [[ "$1" =~ ^[0-9]+$ ]]; }
entre() { es_entero "$1" && [ "$1" -ge "$2" ] && [ "$1" -le "$3" ]; }

fallos=0
correcto() { echo "  [OK]      $1"; }
revisar()  { echo "  [REVISAR] $1"; fallos=$((fallos + 1)); }
info()     { echo "  [INFO]    $1"; }

HAB=$(leer_env Correo__Habilitado)
SRV=$(leer_env Correo__Servidor)
PUERTO=$(leer_env Correo__Puerto)
SSL=$(leer_env Correo__UsarSsl)
USR=$(leer_env Correo__Usuario)
PASS=$(leer_env Correo__Clave)
DE=$(leer_env Correo__De)
NOMBRE=$(leer_env Correo__NombreDe)
TIMEOUT=$(leer_env Correo__TimeoutSegundos)

JOB=$(leer_env Notificaciones__HabilitadoJob)
INTERVALO=$(leer_env Notificaciones__IntervaloSegundos)
LOTE=$(leer_env Notificaciones__TamanoLote)
INTENTOS=$(leer_env Notificaciones__MaximoIntentos)
BACKOFF=$(leer_env Notificaciones__BackoffBaseSegundos)
VALIDAR_SP=$(leer_env Notificaciones__ValidarDefinicionesSp)
CORREO_INT=$(leer_env Notificaciones__CorreoInterno)
BANDEJA=$(leer_env Notificaciones__TamanoBandeja)

SEED=$(leer_env RUN_SEED)
ADMIN=$(leer_env CREATE_ADMIN_USER)
MIG=$(leer_env Database__AplicarMigracionesAlArrancar)
CS=$(leer_env Database__ConnectionString)

# Valores por defecto del código cuando la clave no existe en el .env.
PUERTO=${PUERTO:-587}
SSL=${SSL:-true}
TIMEOUT=${TIMEOUT:-30}
NOMBRE=${NOMBRE:-ORKIN}
INTERVALO=${INTERVALO:-60}
LOTE=${LOTE:-20}
INTENTOS=${INTENTOS:-3}
BACKOFF=${BACKOFF:-60}
VALIDAR_SP=${VALIDAR_SP:-true}
BANDEJA=${BANDEJA:-50}
HAB=${HAB:-false}
JOB=${JOB:-false}

echo "== 0. Archivo =="
perm=$(stat -c '%a' .env.api 2>/dev/null || echo '?')
echo "  .env.api: $BASE/.env.api  permisos=$perm"
[ "$perm" = "600" ] && correcto "permisos 600" || revisar "permisos $perm (esperado 600)"

echo
echo "== 1. Configuración efectiva (secretos ocultos) =="
printf '  Correo__Habilitado        = %s\n' "$HAB"
printf '  Correo__Servidor          = %s\n' "${SRV:-<vacío>}"
printf '  Correo__Puerto            = %s\n' "$PUERTO"
printf '  Correo__UsarSsl           = %s\n' "$SSL"
printf '  Correo__Usuario           = %s\n' "$([ -n "$USR" ] && echo '(configurado)' || echo '(vacío)')"
printf '  Correo__Clave             = %s\n' "$([ -n "$PASS" ] && echo '(configurada, no se muestra)' || echo '(vacía)')"
printf '  Correo__De                = %s\n' "${DE:-<vacío>}"
printf '  Correo__NombreDe          = %s\n' "$NOMBRE"
printf '  Correo__TimeoutSegundos   = %s\n' "$TIMEOUT"
printf '  Notificaciones__HabilitadoJob = %s\n' "$JOB"
printf '  Notificaciones__IntervaloSegundos = %s\n' "$INTERVALO"
printf '  Notificaciones__TamanoLote = %s\n' "$LOTE"
printf '  Notificaciones__MaximoIntentos = %s\n' "$INTENTOS"
printf '  Notificaciones__BackoffBaseSegundos = %s\n' "$BACKOFF"
printf '  Notificaciones__ValidarDefinicionesSp = %s\n' "$VALIDAR_SP"
printf '  Notificaciones__CorreoInterno = %s\n' "${CORREO_INT:-<vacío>}"
printf '  Notificaciones__TamanoBandeja = %s\n' "$BANDEJA"
printf '  Database__AplicarMigracionesAlArrancar = %s\n' "${MIG:-<vacío>}"
printf '  RUN_SEED                  = %s\n' "${SEED:-<vacío>}"
printf '  CREATE_ADMIN_USER         = %s\n' "${ADMIN:-<vacío>}"

echo
echo "== 2. Validación local (mismas reglas que el validador de la API al arrancar) =="
entre "$PUERTO" 1 65535 && correcto "Puerto 1..65535" || revisar "Puerto '$PUERTO' fuera de 1..65535"
entre "$TIMEOUT" 1 300 && correcto "Timeout 1..300" || revisar "Timeout '$TIMEOUT' fuera de 1..300"

if es_true "$HAB"; then
  [ -n "$SRV" ] && correcto "Servidor presente" || revisar "Habilitado=true pero Servidor vacío"
  if [ -n "$DE" ] && [[ "$DE" == *@* && "$DE" != *[[:space:]]* ]]; then
    correcto "Remitente '$DE' parece válido"
  else
    revisar "Habilitado=true pero De no parece correo"
  fi
else
  info "Correo deshabilitado: Servidor/De no se exigen al arrancar."
fi

if { [ -z "$USR" ] && [ -z "$PASS" ]; } || { [ -n "$USR" ] && [ -n "$PASS" ]; }; then
  correcto "Usuario y Clave van juntos, o ninguno"
else
  revisar "Usuario y Clave deben ir juntos, o ninguno de los dos"
fi

# El servidor SMTP suele exigir que el sobre use una dirección propiedad del usuario
# autenticado. No se puede decidir por código sin conocer al proveedor (hay alias válidos),
# pero sí vale la pena señalarlo: el error 5.7.1 "Sender address rejected: not owned by
# user" se entiende mejor cuando De y Usuario se comparan antes del envío.
if es_true "$HAB" && [ -n "$USR" ] && [ -n "$DE" ] && [ "${DE,,}" != "${USR,,}" ]; then
  revisar "Correo__De difiere del usuario SMTP: el servidor puede rechazarlo con 5.7.1 (sender not owned). Use una dirección autorizada para ese usuario."
fi

entre "$INTERVALO" 5 3600 && correcto "Intervalo 5..3600" || revisar "Intervalo '$INTERVALO' fuera de 5..3600"
entre "$LOTE" 1 500 && correcto "TamanoLote 1..500" || revisar "TamanoLote '$LOTE' fuera de 1..500"
entre "$INTENTOS" 1 10 && correcto "MaximoIntentos 1..10" || revisar "MaximoIntentos '$INTENTOS' fuera de 1..10"
entre "$BACKOFF" 1 3600 && correcto "Backoff 1..3600" || revisar "Backoff '$BACKOFF' fuera de 1..3600"
entre "$BANDEJA" 1 200 && correcto "TamanoBandeja 1..200" || revisar "TamanoBandeja '$BANDEJA' fuera de 1..200"
if [ -n "$CORREO_INT" ] && [[ "$CORREO_INT" != *@* || "$CORREO_INT" == *[[:space:]]* ]]; then
  revisar "CorreoInterno no parece una dirección"
else
  correcto "CorreoInterno vacío o válido"
fi

echo
echo "== 3. Estado esperado en staging (ya sembrado) =="
if es_true "$HAB"; then
  revisar "Correo__Habilitado=true: se enviarán correos reales"
else
  correcto "Correo__Habilitado=false (esperado hasta validar SMTP)"
fi
if es_true "$JOB"; then
  revisar "Notificaciones__HabilitadoJob=true: recoge y envía cada ${INTERVALO}s"
else
  correcto "Notificaciones__HabilitadoJob=false (esperado)"
fi
[ -n "$PASS" ] && revisar "Correo__Clave configurada: confirma que es la válida" || correcto "Correo__Clave vacía"
es_true "$MIG" && correcto "Migraciones automáticas en true (permanente)" || revisar "Database__AplicarMigracionesAlArrancar debería ser true"
case "$(printf '%s' "$SEED" | tr '[:upper:]' '[:lower:]')" in
  false|'') correcto "RUN_SEED=false tras la primera arrancada" ;;
  *) revisar "RUN_SEED=$SEED; dejar false tras la primera arrancada" ;;
esac
case "$(printf '%s' "$ADMIN" | tr '[:upper:]' '[:lower:]')" in
  false|'') correcto "CREATE_ADMIN_USER=false tras la primera arrancada" ;;
  *) revisar "CREATE_ADMIN_USER=$ADMIN; dejar false tras la primera arrancada" ;;
esac

echo
echo "== 4. Red y TLS =="
if [ -z "$SRV" ]; then
  revisar "Sin Correo__Servidor; no se puede probar red"
else
  ips=$(getent ahostsv4 "$SRV" 2>/dev/null | awk '{print $1}' | sort -u | tr '\n' ' ')
  [ -n "$ips" ] && correcto "DNS $SRV -> $ips" || revisar "DNS $SRV no resuelve"

  tcp_ok=0
  if command -v nc >/dev/null 2>&1; then
    timeout "$((TIMEOUT + 2))" nc -z -w "$TIMEOUT" "$SRV" "$PUERTO" 2>/dev/null && tcp_ok=1
  else
    timeout "$((TIMEOUT + 2))" bash -c "exec 3<>/dev/tcp/$SRV/$PUERTO" 2>/dev/null && tcp_ok=1
  fi
  [ "$tcp_ok" -eq 1 ] && correcto "TCP $SRV:$PUERTO abierto" || revisar "TCP $SRV:$PUERTO cerrado/firewall"

  if [ "$tcp_ok" -eq 1 ]; then
    if es_true "$SSL"; then
      if [ "$PUERTO" = "465" ]; then
        modo="TLS directo (465)"
        cmd=(openssl s_client -connect "$SRV:$PUERTO" -servername "$SRV")
      else
        modo="STARTTLS ($PUERTO)"
        cmd=(openssl s_client -starttls smtp -connect "$SRV:$PUERTO" -servername "$SRV")
      fi
      salida=$(printf 'QUIT\r\n' | timeout "$((TIMEOUT + 5))" "${cmd[@]}" 2>&1 || true)
      if printf '%s\n' "$salida" | grep -qiE 'SSL-Session|Protocol +:|Cipher is|Verify return code'; then
        correcto "$modo negociado"
        printf '%s\n' "$salida" | grep -E 'Protocol +:|Cipher is|Verify return code|subject=|issuer=' | head -n 6 | sed 's/^/      /'
      else
        revisar "$modo no se completó"
        printf '%s\n' "$salida" | tail -n 8 | sed 's/^/      /'
      fi
    else
      revisar "Correo__UsarSsl=false: la conexión va en claro"
    fi

    if command -v nc >/dev/null 2>&1; then
      ehlo=$(printf 'EHLO orkin-test\r\nQUIT\r\n' | timeout "$((TIMEOUT + 5))" nc "$SRV" "$PUERTO" 2>/dev/null || true)
      echo "    Respuesta SMTP (EHLO):"
      printf '%s\n' "$ehlo" | grep -E '^[0-9]{3}' | head -n 10 | sed 's/^/      /'
    fi
  fi
fi

echo
echo "== 5. Prueba real con swaks (solo si tú la pides explícitamente) =="
if ! command -v swaks >/dev/null 2>&1; then
  info "swaks no instalado: sudo apt-get install -y swaks. No se envió nada."
elif [ -z "${ORKIN_DESTINO:-}" ]; then
  info "Define ORKIN_DESTINO=...@dominio.com para enviar un correo de prueba. No se envió nada."
elif [ -z "$USR" ] || [ -z "$PASS" ] || [ -z "$DE" ]; then
  revisar "Faltan Usuario/Clave/De para autenticar con swaks"
else
  args=(--to "$ORKIN_DESTINO" --from "$DE" --server "$SRV" --port "$PUERTO"
        --auth-user "$USR" --auth-password "$PASS" --timeout "$TIMEOUT"
        --header 'Subject: Prueba SMTP ORKIN' --body 'Prueba de configuración SMTP del despliegue ORKIN.')
  if es_true "$SSL"; then
    if [ "$PUERTO" = "465" ]; then args+=(--tls-on-connect); else args+=(--tls); fi
  fi
  echo "    Enviando a $ORKIN_DESTINO ... (la clave no se muestra)"
  swaks "${args[@]}" 2>&1 | sed 's/^/      /'
fi

echo
echo "== 6. API (opcional; requiere jq y un usuario con permiso NOTIFICACIONES.CONFIGURAR) =="
API="${API_URL:-https://192.168.1.25}"
if curl -k -fsS --max-time 8 "$API/health/ready" >/dev/null 2>&1; then
  correcto "/health/ready responde 200"
else
  revisar "/health/ready no responde 200"
fi

if command -v jq >/dev/null 2>&1 && [ -n "${ORKIN_CREDENCIAL:-}" ] && [ -n "${ORKIN_PASSWORD:-}" ]; then
  cuerpo=$(jq -n --arg c "$ORKIN_CREDENCIAL" --arg p "$ORKIN_PASSWORD" \
    '{credencial:$c, contrasena:$p, recordar:false}')
  token=$(curl -k -fsS --max-time 15 -H 'Content-Type: application/json' \
    -d "$cuerpo" "$API/api/auth/login" | jq -r '.datos.token // empty' 2>/dev/null || true)
  if [ -n "$token" ]; then
    correcto "login OK; token obtenido (no se muestra)"
    echo "    GET /api/notificaciones/configuracion:"
    curl -k -fsS --max-time 15 -H "Authorization: Bearer $token" \
      "$API/api/notificaciones/configuracion" | jq '.datos' | sed 's/^/      /'
    echo "    POST /api/notificaciones/procesar:"
    curl -k -fsS --max-time 60 -X POST -H "Authorization: Bearer $token" \
      "$API/api/notificaciones/procesar" | jq '{exito, codigo, mensaje, datos}' | sed 's/^/      /'
  else
    revisar "No se obtuvo token; revisa credenciales/permisos"
  fi
else
  info "Exporta ORKIN_CREDENCIAL y ORKIN_PASSWORD para consultar los endpoints."
fi

echo
echo "== 7. Cola y auditoría en SQL (opcional; requiere sqlcmd) =="
if ! command -v sqlcmd >/dev/null 2>&1; then
  info "sqlcmd no instalado; omito la consulta."
elif [ -z "$CS" ]; then
  revisar "Sin Database__ConnectionString"
else
  cs_valor() {
    printf '%s' "$CS" | tr ';' '\n' | grep -i -m1 "^$1=" | sed -E 's/^[^=]+=//' | sed 's/\r$//'
  }
  ss=$(cs_valor Server);  [ -z "$ss" ] && ss=$(cs_valor 'Data Source')
  dd=$(cs_valor Database); [ -z "$dd" ] && dd=$(cs_valor 'Initial Catalog')
  uu=$(cs_valor 'User Id')
  pp=$(cs_valor Password); [ -z "$pp" ] && pp=$(cs_valor Pwd)
  if [ -n "$ss" ] && [ -n "$dd" ] && [ -n "$uu" ] && [ -n "$pp" ]; then
    sqlcmd -S "$ss" -d "$dd" -U "$uu" -P "$pp" -C -W -h -1 -Q "
SET NOCOUNT ON;
PRINT '-- NotificacionEnviada (últimas 10) --';
SELECT TOP 10 CONVERT(varchar(36), n.Id), e.Codigo, n.Intentos, n.Destinatario,
       LEFT(ISNULL(n.Error,''), 120)
FROM dbo.NotificacionEnviada n
JOIN dbo.EstadoNotificacionCatalogo e ON e.Id = n.EstadoId
ORDER BY n.CreatedAt DESC;
PRINT '-- JobEjecucion (últimas 10) --';
SELECT TOP 10 CONVERT(varchar(10), IniciadoUtc, 120), Nombre, Operacion, Estado,
       Encolados, Enviados, Fallidos, LEFT(ISNULL(Mensaje,''), 120)
FROM int.JobEjecucion ORDER BY IniciadoUtc DESC;
" 2>&1 | head -n 40 | sed 's/^/      /'
  else
    revisar "No pude parsear la conexión a BD desde .env.api"
  fi
fi

echo
if [ "$fallos" -eq 0 ]; then
  echo "RESULTADO: sin incidencias locales. Falta confirmar la autenticación SMTP con swaks/proveedor."
else
  echo "RESULTADO: $fallos punto(s) a revisar. No corrijas solo .env.api en el servidor: cambia STAGING_API_ENV_FILE/PROD_API_ENV_FILE y vuelve a correr el workflow."
fi
