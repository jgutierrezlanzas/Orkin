# Despliegue en Ubuntu · self-hosted runner

Este documento deja claro **qué se instala, dónde viven los archivos y cómo se comprueba** que un despliegue funcionó. La configuración sensible no está aquí ni en el repositorio: vive en **cuatro secrets de GitHub** (dos por entorno) y se escribe en el servidor con permiso 600.

## Qué hace el pipeline

| Workflow | Rama disparadora | Secrets | Directorio en Ubuntu | Proyecto Compose |
|---|---|---|---|---|
| `.github/workflows/deploy-staging.yml` | merge del PR `develop-azapata → staging` (base `staging`) | `STAGING_API_ENV_FILE`, `STAGING_WEB_ENV_FILE` | `/var/www/staging/orkin` | `orkin-staging` |
| `.github/workflows/deploy-production.yml` | `main` (merge del PR) | `PROD_API_ENV_FILE`, `PROD_WEB_ENV_FILE` | `/var/www/prod/orkin` | `orkin-prod` |

`develop-azapata` es la rama de trabajo: **un push a ella no despliega**. Proteger `staging` y `main` en *Settings → Branches* para que solo se pueda escribir mediante PR.

Cada workflow tiene **dos jobs separados y secuenciales**:

1. `backend`: sincroniza código, escribe `.env.api` y `.env.web`, valida que no se mezclen sus variables, construye y levanta solo `api`, comprueba `/health` y `/health/ready`.
2. `frontend` (`needs: backend`): reutiliza ambos archivos, construye y levanta solo `web`, comprueba `/health`, que se sirve la SPA y que el WASM recibió la `API_URL`.

La separación es el punto clave:

| Archivo en el servidor | Lo recibe | Contenido |
|---|---|---|
| `.env.api` | Solo el contenedor `api` | Base de datos, JWT, CORS, correo, notificaciones, semilla |
| `.env.web` | Solo el contenedor `web` | Exposición (Traefik/IP, dominios, `API_URL`, nombres de contenedor) |

Además, `.env.web` es la **fuente de interpolación de Compose**: todos los comandos llevan `--env-file .env.web`. Así la web no recibe credenciales de BD, JWT ni SMTP aunque el compose se ejecute desde el mismo directorio.

> **Importante:** no hay comando de migraciones que ejecutar a mano. La API aplica **solo las pendientes** al arrancar cuando `Database__AplicarMigracionesAlArrancar=true` en `.env.api` (valor que el workflow exige y las plantillas traen en `true`). Las ya aplicadas no se tocan, así que es seguro dejarlo en `true` en cada despliegue. Cada entorno usa su **propio nombre** de BD de plataforma, el que escribas en `Database__ConnectionString` (por ejemplo `ORKIN_STAGING` y `ORKIN_PROD`): el código no asume ninguno. La guarda compara el nombre **exacto** `SINCOERPORKIN`, así que nombres como `SINCOERPORKIN_STAGING` no se confunden con la BD del ERP. **Nunca** apuntar a la BD del ERP `SINCOERPORKIN`: el workflow lo rechaza y la API tiene una segunda guarda en runtime.

## 1. Preparar Ubuntu

Si ya instalaste Docker con el script oficial, salta el bloque de instalación y verifica al final.

```bash
sudo apt-get update
sudo apt-get install -y ca-certificates curl git rsync

sudo install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg \
  | sudo gpg --dearmor -o /etc/apt/keyrings/docker.gpg
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.gpg] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null

sudo apt-get update
sudo apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker "$USER"
```

**Cerrar sesión y volver a entrar** para que el grupo `docker` tome efecto. Luego:

```bash
docker version
docker compose version
```

Directorios y red (una sola vez):

```bash
sudo mkdir -p /var/www/staging/orkin /var/www/prod/orkin
sudo chown -R "$USER":"$USER" /var/www/staging /var/www/prod
docker network create proxy-net
```

> Si el runner se registra como servicio con otro usuario (por ejemplo `actions`), ajusta el `chown` a ese usuario: necesita poder crear y borrar archivos en esos dos directorios.

`proxy-net` es externa en el compose. Se usa tanto con Traefik como con el proxy nginx; no hay que crearla por entorno.

### 1.1. Levantar el proxy (una sola vez)

Los contenedores de ORKIN **no publican puertos**: solo escuchan `8080` por dentro y dependen de un proxy en `proxy-net`. Si no hay proxy, `https://IP` da *connection refused* aunque los contenedores estén `healthy`.

Con `PROXY_MODE=traefik` (la configuración de staging por IP), levantar Traefik antes o después del primer deploy, desde el directorio que ya sincronizó el workflow:

```bash
cd /var/www/staging/orkin/deploy/traefik
docker compose up -d
docker ps --format '{{.Names}} | {{.Ports}}' | grep orkin-traefik
```

Debe publicar `0.0.0.0:80->80/tcp` y `0.0.0.0:443->443/tcp` y estar en `proxy-net`. Los archivos `deploy/traefik/docker-compose.yml` y `deploy/traefik/traefik.yml` llegan al servidor con el rsync del workflow. La configuración estática publica `web` (80) y `websecure` (443), redirige HTTP→HTTPS y solo descubre contenedores con `traefik.enable=true`.

Si ya hay otro Traefik en el servidor, **no levantes un segundo**: agrega esa red al contenedor existente y comprueba que tenga los entrypoints `web`/`websecure`.

> **Versión:** usar Traefik **≥ 3.6.1** con Docker 29 o superior. Las versiones antiguas (p. ej. `v3.2`) fijan la API de Docker en `1.24`; el daemon la rechaza con `client version 1.24 is too old. Minimum supported API version is 1.40`, el proveedor Docker no descubre contenedores y todo responde `404`. Si ves ese error en `docker logs orkin-traefik`, actualiza la imagen — no es problema de las reglas ni de las labels.

## 2. Preparar GitHub

1. **Secrets** → *Settings → Secrets and variables → Actions → New repository secret*. Crear estos cuatro:

   | Secret | Se escribe en el servidor como | Plantilla de origen |
   |---|---|---|
   | `STAGING_API_ENV_FILE` | `/var/www/staging/orkin/.env.api` | `deploy/env/staging.api.env.example` |
   | `STAGING_WEB_ENV_FILE` | `/var/www/staging/orkin/.env.web` | `deploy/env/staging.web.env.example` |
   | `PROD_API_ENV_FILE` | `/var/www/prod/orkin/.env.api` | `deploy/env/production.api.env.example` |
   | `PROD_WEB_ENV_FILE` | `/var/www/prod/orkin/.env.web` | `deploy/env/production.web.env.example` |

   Los secrets anteriores `STAGING_ENV_FILE` y `PROD_ENV_FILE` **ya no se usan**: puedes borrarlos después de crear los nuevos.

2. **Environments** → *Settings → Environments → production* → agregar *required reviewers*. El workflow ya declara `environment: production`; los reviewers se configuran en la UI, no en YAML.
3. **Runner** → *Settings → Actions → Runners → New self-hosted runner (Linux x64)*. Ejecutar los comandos que muestra GitHub como el usuario con acceso a Docker y a `/var/www/...`. La etiqueta es la estándar `self-hosted`, la que usan ambos workflows.
4. Opcional: en `deploy-staging.yml` y `deploy-production.yml` se puede quitar `workflow_dispatch` si no se quiere disparo manual.

## 3. Preparar los ENV_FILE

Hay **cuatro plantillas**, sin secretos reales:

- `deploy/env/staging.api.env.example`
- `deploy/env/staging.web.env.example`
- `deploy/env/production.api.env.example`
- `deploy/env/production.web.env.example`

Fuera del repositorio:

```bash
cp deploy/env/staging.api.env.example    ~/staging.api.env
cp deploy/env/staging.web.env.example    ~/staging.web.env
cp deploy/env/production.api.env.example ~/production.api.env
cp deploy/env/production.web.env.example ~/production.web.env

nano ~/staging.api.env ~/staging.web.env
nano ~/production.api.env ~/production.web.env
```

Generar la clave de firma (mínimo 32 bytes) y usar una distinta en cada entorno:

```bash
openssl rand -base64 48
```

Pegar cada archivo completo en su secreto correspondiente (tabla del paso 2). **Los archivos rellenados nunca se commitean**: `.gitignore` excluye `/deploy/env/*.env` y `/deploy/env/*.env.*`, pero permite las plantillas `*.env.example`. Si algún día sale un secreto en un commit, se rota; borrarlo del commit siguiente no lo quita del historial.

Los workflows rechazan el despliegue si:

- Queda un `RELLENAR_*` en una variable crítica.
- `.env.api` contiene `API_URL`, `PROXY_MODE`, `TRAEFIK_*`, dominios, `ROUTER_PREFIX`, `CERT_RESOLVER`, `HTTP_PORT` o `*_CONTAINER_NAME`.
- `.env.web` contiene `Database__*`, `Seguridad__*`, `Correo__*`, `Notificaciones__*`, `Cors__*`, `RUN_SEED`, `CREATE_ADMIN_USER` o `ADMIN_*`.
- `API_URL` y CORS no describen el mismo modelo de origen (ver abajo).

**No dejar comentarios inline** (`#` detrás de un valor): se leen como parte del valor.

### Qué va en cada archivo

| Variable | Archivo | Para qué |
|---|---|---|
| `Database__ConnectionString` | `.env.api` | Base de la **plataforma**, no la del ERP. El nombre lo elige cada entorno; no hay nombre fijo en el código. |
| `Database__AplicarMigracionesAlArrancar` | `.env.api` | `true`: la API aplica las pendientes al arrancar (`MigrateAsync`, idempotente). El workflow exige el valor y rechaza solo el nombre exacto `SINCOERPORKIN`. |
| `Database__EnableSensitiveDataLogging` | `.env.api` | `false` siempre fuera de desarrollo; con `true`, EF Core escribe valores de parámetros en logs/excepciones. |
| `Seguridad__ClaveFirma` | `.env.api` | JWT; distinta por entorno. |
| `Correo__*`, `Notificaciones__*` | `.env.api` | Correo y job; apagados hasta validar SMTP. |
| `RUN_SEED`, `CREATE_ADMIN_USER`, `ADMIN_*` | `.env.api` | Semilla y administrador inicial (solo primera instalación). |
| `Cors__Origenes__0` | `.env.api` | **Origen de la web** que el navegador envía en cada llamada. |
| `API_URL` | `.env.web` | La inyecta el entrypoint en `wwwroot/appsettings.json` del WASM. Es la **raíz del origen de la API**, sin `/api`: los servicios ya piden `api/...`. |
| `PROXY_MODE` | `.env.web` | `traefik` (default) o `nginx`. En modo nginx el pipeline levanta y comprueba `proxy` al final. |
| `TRAEFIK_MODE`, `TRAEFIK_IP`, `TRAEFIK_RULE_API`, `TRAEFIK_RULE_WEB`, prioridades | `.env.web` | Enrutamiento por dominio o por IP. |
| `DOMAIN_NAME`, `DOMAIN_API`, `ROUTER_PREFIX`, `CERT_RESOLVER`, `HTTP_PORT`, `*_CONTAINER_NAME` | `.env.web` | Exposición e interpolación del compose. |

**CORS no es lo mismo que `API_URL` cuando hay dominios separados.** `Cors__Origenes__0` es el origen desde el que se sirve la web; `API_URL` es el servidor al que llama el WASM. En staging por IP o con nginx, web y API comparten origen y ambos valores coinciden. En producción con dominios distintos: `Cors__Origenes__0=https://DOMINIO_WEB` y `API_URL=https://DOMINIO_API`. El workflow valida esta relación para que dos secrets separados no puedan divergir.

### Primera arrancada de una base de plataforma vacía

1. Deja `Database__AplicarMigracionesAlArrancar=true` (las plantillas ya lo traen) y `Database__EnableSensitiveDataLogging=false`. No hay que ejecutar `dotnet ef`: la API aplica las pendientes al arrancar y no vuelve a tocar las ya aplicadas. Escribe en `Database__ConnectionString` el nombre de la BD de plataforma de ese entorno, nunca `SINCOERPORKIN`.
2. En `.env.api`, pon `RUN_SEED=true` y `CREATE_ADMIN_USER=true`, y rellena `ADMIN_EMAIL`/`ADMIN_PASSWORD` (mínimo 10 caracteres, con mayúscula y dígito). `RUN_SEED` es necesario en esta arrancada porque la migración `ConsecutivoPlantilla` vacía `dbo.TipoConsecutivoCatalogo` y la semilla es la que repone sus filas. Actualiza el secreto de API correspondiente.
3. Corre el workflow una vez. La siembra carga catálogos y parámetros; el administrador se crea solo si `seg.Usuario` está vacía y el rol indicado por el parámetro existe.
4. Verifica que puedes entrar. Luego vuelve a `RUN_SEED=false` y `CREATE_ADMIN_USER=false` en el secreto y corre el workflow otra vez. Con `CREATE_ADMIN_USER=false`, `ADMIN_*` ya no se usa.
5. Carga al menos un tipo de cambio desde la pantalla *Tipos de cambio*. La siembra no trae valores de dólar: mientras no haya ninguno, la pantalla de cotizar muestra «sin tipo de cambio» y `GET /api/catalogos/tipos-cambio/vigente?fecha=...` responde `404 TIPO_CAMBIO_NO_ENCONTRADO` (no un 500). Si hay valores pero ninguno corresponde a la fecha elegida, se usa el último registrado y la pantalla avisa con su fecha; si ese último es posterior a la fecha de la cotización, también lo avisa.

`RUN_SEED` es idempotente por `Codigo`, pero dejarlo en `true` de forma permanente no aporta nada y puede volver a insertar catálogos que falten. `CREATE_ADMIN_USER` ya se saltea solo si hay usuarios, pero también conviene dejarlo en `false`.

### Staging por IP (sin dominio)

La plantilla web de staging viene en `TRAEFIK_MODE=ip`. Traefik decide por `Host`, así que con una sola IP no puede haber dos routers con el mismo host: la API y la web comparten origen y se distinguen por path.

| Regla (en `.env.web`) | Prioridad | Destino |
|---|---|---|
| ``Host(IP) && (PathPrefix(`/api`) \|\| Path(`/health`) \|\| Path(`/health/ready`))`` | 10 | API |
| `Host(IP)` | 1 | Web |

Traefik no quita el prefijo y los controladores ya están en `/api/...`, así que no hace falta reescribir nada. En este modo, `API_URL` (en `.env.web`) y `Cors__Origenes__0` (en `.env.api`) son la misma raíz HTTPS sin `/api`.

### ¿Hay que poner puertos en el CORS?

No por tener dos contenedores. El `8080` de cada contenedor es **interno** y el navegador nunca lo ve: CORS se compara con el origen que el navegador usa para abrir la página. Con Traefik en el puerto HTTPS estándar, ese origen es `https://IP` y no lleva puerto.

| Exposición real | `API_URL` (en `.env.web`) | `Cors__Origenes__0` (en `.env.api`) |
|---|---|---|
| Traefik `websecure` en 443 | `https://IP` | `https://IP` |
| Traefik `websecure` en `8443` | `https://IP:8443` | `https://IP:8443` |
| nginx en `HTTP_PORT=80` | `http://IP` | `http://IP` |
| nginx en `HTTP_PORT=8080` | `http://IP:8080` | `http://IP:8080` |

Regla práctica: **el puerto va en los dos archivos o en ninguno**, y siempre es el puerto externo por el que entra el navegador. Si Traefik publica `websecure` en `8443`, deja las reglas como ``Host(`IP`)`` (Traefik ignora el puerto en `Host`) y cambia `API_URL` y CORS a `https://IP:8443`. El workflow ya valida que ambos valores coincidan en modo IP/nginx.

En modo IP, **`CERT_RESOLVER` se deja vacío**: ACME no emite certificados para una IP y Traefik sirve su certificado self-signed. Poner `CERT_RESOLVER=traefik` es un error: `traefik` no es un resolver definido y la ruta queda fuera de servicio. Los probadores verán la advertencia de certificado la primera vez; se acepta una vez y sigue. Verificar desde fuera con `curl -k` (el `-k` es solo por el certificado self-signed):

```bash
curl -k https://IP_DEL_SERVIDOR/health/ready
curl -k https://IP_DEL_SERVIDOR/          # debe devolver el HTML de la SPA

# Si publicaste websecure en otro puerto, el puerto va en la URL:
curl -k https://IP_DEL_SERVIDOR:8443/health/ready
```

Cuando tengas el dominio de staging, migrar sin tocar los workflows: en `.env.web`, comentar `TRAEFIK_IP`/`TRAEFIK_RULE_*`/prioridades, poner `TRAEFIK_MODE=dominio`, llenar `DOMAIN_NAME` y `DOMAIN_API`, cambiar `CERT_RESOLVER` al de tu Traefik y actualizar `API_URL`. En `.env.api`, cambiar `Cors__Origenes__0` al origen de la web (`https://DOMAIN_NAME`). Producción ya viene en modo `dominio` y el workflow rechaza `ip` allí.

## 4. Disparar y ver el resultado

**Staging se despliega al mergear el PR**, no con un push directo:

```bash
git push origin develop-azapata        # solo actualiza la rama de trabajo; NO despliega
# GitHub → Pull requests → New pull request
#   base: staging   ← comparar: develop-azapata
#   Merge pull request  → ese merge dispara Deploy ORKIN · Staging
```

Si la rama `staging` aún no existe, créala una vez desde `develop-azapata` y súbela:

```bash
git branch staging
git push -u origin staging
```

Producción es igual: PR a `main` con reviewers y protección de rama; al mergear corre `Deploy ORKIN · Production`. Para forzar un despliegue sin PR, usa *Actions → Deploy ORKIN · Staging → Run workflow* (`workflow_dispatch`).

En *Actions* se ve `Deploy ORKIN · Staging` / `Deploy ORKIN · Production` con un job `Backend · API` y otro `Frontend · Web`. Si el primero falla, el segundo no corre.

El rsync usa `--delete` pero excluye `/.env`, `/.env.api`, `/.env.web` y los compose generados en la raíz, así que los secretos sobreviven a despliegues posteriores. Ambos archivos se reescriben en cada corrida desde los secrets de GitHub.

## 5. Comprobaciones manuales de salud

Staging:

```bash
cd /var/www/staging/orkin
docker compose --env-file .env.web -p orkin-staging -f docker-compose.yml ps

API=$(docker compose --env-file .env.web -p orkin-staging -f docker-compose.yml ps -q api)
WEB=$(docker compose --env-file .env.web -p orkin-staging -f docker-compose.yml ps -q web)

docker exec "$API" curl -fsS http://127.0.0.1:8080/health        # vivo
docker exec "$API" curl -fsS http://127.0.0.1:8080/health/ready  # vivo + base
docker exec "$WEB" curl -fsS http://127.0.0.1:8080/health        # web sirviendo
```

Producción: cambiar el directorio por `/var/www/prod/orkin` y el proyecto por `orkin-prod`.

Si `PROXY_MODE=nginx`, agregar `-f docker-compose.nginx.yml` a los comandos `docker compose` para ver también el servicio `proxy`. Las sondas internas de API y Web son idénticas en ambos modos.

Con Traefik, desde afuera. Staging por IP usa `-k` por el certificado self-signed; cuando pases a dominio con certificado real se quita:

```bash
curl -k https://IP_DEL_SERVIDOR/health/ready              # staging por IP
curl -fsS https://stg-api.orkin.example.com/health/ready # staging por dominio
curl -fsS https://api.orkin.example.com/health/ready     # producción
```

Comprobar la separación **sin imprimir valores sensibles**:

```bash
grep -Eq '^(Database__|Seguridad__|Correo__|Notificaciones__|Cors__|RUN_SEED|CREATE_ADMIN_USER|ADMIN_)=' .env.web \
  && echo 'ERROR: la web tiene variables de API' || echo 'OK: web sin variables de API'
grep -Eq '^(API_URL|PROXY_MODE|TRAEFIK_|DOMAIN_|ROUTER_PREFIX|CERT_RESOLVER|HTTP_PORT|.*_CONTAINER_NAME)=' .env.api \
  && echo 'ERROR: la API tiene variables de exposición' || echo 'OK: API sin exposición'
stat -c '%a %n' .env.api .env.web   # debe mostrar 600 para ambos
```

## 6. Pasar a nginx más adelante

1. Cambiar `PROXY_MODE=nginx` en `.env.web` y actualizar el secreto web correspondiente (`STAGING_WEB_ENV_FILE` o `PROD_WEB_ENV_FILE`).
2. Revisar `API_URL` en `.env.web` y `Cors__Origenes__0` en `.env.api`: con nginx, ambos son el mismo origen de la web, **sin `/api`**. Actualizar ambos secrets si hace falta.
3. Volver a correr el workflow: detecta el modo y agrega automáticamente `docker-compose.nginx.yml`.

`deploy/nginx/default.conf` termina en HTTP. Para HTTPS hay que poner un terminador TLS delante o migrar esa configuración a `listen 443` con certificados. No activar Traefik y nginx sobre el mismo dominio/puerto al mismo tiempo.

## 7. Correo

El pipeline no envía correos: `Correo__Habilitado=false` y `Notificaciones__HabilitadoJob=false` en las plantillas de API. Cuando se tengan credenciales SMTP válidas, se cambian esas variables en `.env.api`, se actualiza el secreto de API correspondiente y se vuelve a correr el workflow; no hace falta recompilar.

El puerto `587` con STARTTLS responde; la autenticación con las credenciales probadas fue rechazada (`535 5.7.8`) y el puerto `25` no abre conexión desde la máquina de desarrollo. No habilitar el envío real hasta confirmar el mecanismo con el proveedor.

Para confirmar las credenciales actuales sin tocar la API, correr `scripts/probar-correo.sh` en el servidor y, si `swaks` está instalado, exportar `ORKIN_DESTINO=una@correo.com`. El script lee la clave de `.env.api` y no la imprime. Un `235`/`2.0.0 OK` habilita el envío; un `535` significa que hay que hablar con el proveedor, no cambiar código.

La campana y `/notificaciones` muestran **solo los avisos cuyo `Destinatario` es el correo del usuario autenticado**. Por eso `Notificaciones__CorreoInterno` debe ser una dirección de usuario de ORKIN si se quiere ver también en el panel el aviso de requisas erradas. Los botones `Recoger avisos` y `Procesar cola` siguen siendo acciones globales y solo aparecen con `NOTIFICACIONES.CONFIGURAR`.

### Aprobación remota

- En `Plantillas`, quien tiene `PLANTILLAS.EDITAR` o `PLANTILLAS.COPIAR` ve **Solicitar aprobación**. El servidor resuelve a los usuarios activos con `PLANTILLAS.APROBAR` vigente (directo o por rol activo) y les encola un `SOLICITUD_APROBACION`; no hay correos fijos en el `.env.api`.
- En `Requisas`, quien tiene `REQUISAS.EDITAR` ve **Solicitar autorización** para las requisas bloqueadas; los destinatarios se resuelven con `REQUISAS.DESBLOQUEAR` vigente.
- El correo lleva `/notificaciones?abrir=<id>`. Con sesión abierta en el móvil abre la solicitud directo; sin sesión, `RedirectToLogin` conserva el `returnUrl` y, luego del login, vuelve al aviso. No hay auto-login por magic link.
- El botón del panel ejecuta la misma acción que el correo: `PLANTILLAS.APROBAR` → aprobar y bloquear; `REQUISAS.DESBLOQUEAR` → autorizar el desbloqueo y emitir el token. El token se envía al solicitante por correo **y** queda visible en su bandeja, con botón de copiar.
- Las solicitudes de aprobación aparecen en el panel aunque el correo todavía esté `PENDIENTE` o haya fallado: el panel no depende del SMTP. La fila se marca como respondida al ejecutar la acción, lo que impide un doble clic desde dos dispositivos.
- Los enlaces se derivan de `Cors__Origenes__0`; **no** existe `Notificaciones__UrlWeb` en los secrets. Si el origen cambia, hay que actualizar CORS y `.env.web` juntos.

## 8. Rollback y logs

```bash
cd /var/www/staging/orkin
docker compose --env-file .env.web -p orkin-staging -f docker-compose.yml logs -f api
docker compose --env-file .env.web -p orkin-staging -f docker-compose.yml logs -f web
```

Para volver atrás, revertir el commit en la rama correspondiente y hacer push: el workflow reconstruye y levanta de nuevo. No editar a mano los archivos del directorio de destino: el siguiente deploy los sobrescribe.

## 9. Checklist de seguridad

- [ ] Los únicos archivos versionados son los cuatro `*.env.example`, con valores ficticios.
- [ ] Los cuatro secrets están en GitHub, no en el repo; los antiguos `STAGING_ENV_FILE`/`PROD_ENV_FILE` ya no se usan.
- [ ] `.env.api` y `.env.web` en el servidor tienen permiso `600`.
- [ ] `.env.web` no contiene `Database__`, `Seguridad__`, `Correo__`, `Notificaciones__`, `Cors__`, `RUN_SEED`, `CREATE_ADMIN_USER` ni `ADMIN_*`.
- [ ] `.env.api` no contiene `API_URL`, `TRAEFIK_*`, dominios ni nombres de contenedor.
- [ ] La clave JWT es distinta en staging y producción.
- [ ] `Cors__Origenes__0` es el origen de la web (en IP/nginx, igual a `API_URL`; con dominios, `https://DOMAIN_NAME`).
- [ ] El volumen `dp-keys` se respalda: perderlo invalida las credenciales ERP cifradas.
- [ ] `Correo__Habilitado=false` hasta validar SMTP.
- [ ] Ningún workflow ejecuta migraciones contra `10.40.50.1`.
