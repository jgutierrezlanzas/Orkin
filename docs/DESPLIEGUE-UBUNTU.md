# Despliegue en Ubuntu · self-hosted runner

Este documento deja claro **qué se instala, dónde viven los archivos y cómo se comprueba** que un despliegue funcionó. La configuración sensible no está aquí ni en el repositorio: vive en dos secrets de GitHub y se escribe en el servidor con permiso 600.

## Qué hace el pipeline

| Workflow | Rama disparadora | Secrets | Directorio en Ubuntu | Proyecto Compose |
|---|---|---|---|---|
| `.github/workflows/deploy-staging.yml` | `develop-azapata` | `STAGING_ENV_FILE` | `/var/www/staging/orkin` | `orkin-staging` |
| `.github/workflows/deploy-production.yml` | `main` | `PROD_ENV_FILE` | `/var/www/prod/orkin` | `orkin-prod` |

Cada workflow tiene **dos jobs separados y secuenciales**:

1. `backend`: sincroniza código, escribe el `.env`, construye y levanta solo el servicio `api`, comprueba `/health` y `/health/ready`.
2. `frontend` (`needs: backend`): reutiliza el mismo `.env`, construye y levanta solo el servicio `web`, comprueba `/health`, que se sirve la SPA y que el WASM recibió la `API_URL`.

> **Importante:** no hay paso de migraciones. Las plantillas dejan `Database__AplicarMigracionesAlArrancar=false`. **Nunca** apuntar este despliegue a `SINCOERPORKIN` en `10.40.50.1` para escribir.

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

## 2. Preparar GitHub

1. **Secrets** → *Settings → Secrets and variables → Actions → New repository secret*:
   - `STAGING_ENV_FILE`: contenido íntegro del ENV_FILE de staging.
   - `PROD_ENV_FILE`: contenido íntegro del ENV_FILE de producción.
2. **Environments** → *Settings → Environments → production* → agregar *required reviewers*. El workflow ya declara `environment: production`; los reviewers se configuran en la UI, no en YAML.
3. **Runner** → *Settings → Actions → Runners → New self-hosted runner (Linux x64)*. Ejecutar los comandos que muestra GitHub como el usuario con acceso a Docker y a `/var/www/...`. La etiqueta es la estándar `self-hosted`, la que usan ambos workflows.
4. Opcional: en `deploy-staging.yml` y `deploy-production.yml` se puede quitar `workflow_dispatch` si no se quiere disparo manual.

## 3. Preparar los ENV_FILE

Hay **una plantilla por entorno**, sin secretos:

- `deploy/env/staging.env.example`
- `deploy/env/production.env.example`

Fuera del repositorio:

```bash
cp deploy/env/staging.env.example ~/staging.env
cp deploy/env/production.env.example ~/production.env
nano ~/staging.env      # y luego ~/production.env
```

Generar la clave de firma (mínimo 32 bytes):

```bash
openssl rand -base64 48
```

Pegar cada archivo completo en el secreto correspondiente de GitHub. **El archivo rellenado nunca se commitea**: `.gitignore` excluye `/deploy/env/*.env`, `/deploy/env/*.env.*` y `/deploy/.env`, pero permite las plantillas `*.env.example`. Si algún día sale un secreto en un commit, se rota; borrarlo del commit siguiente no lo quita del historial.

Los workflows rechazan el despliegue si queda un `RELLENAR_*` en las variables críticas (BD, clave de firma, dominios, `API_URL` y CORS), y validan `PROXY_MODE ∈ {traefik, nginx}`. **No dejar comentarios inline** (`#` detrás de un valor): se leen como parte del valor.

### Variables que más importa revisar

| Variable | Para qué |
|---|---|
| `API_URL` | La inyecta el entrypoint en `wwwroot/appsettings.json` del WASM. Es la **raíz del origen** de la API, sin `/api`: los servicios ya piden `api/...`. |
| `DOMAIN_NAME`, `DOMAIN_API`, `ROUTER_PREFIX` | Reglas de Traefik. |
| `CERT_RESOLVER` | Nombre del resolver de certificados ya creado en tu Traefik (`cloudflare` por defecto). |
| `Cors__Origenes__0` | Debe coincidir con el origen desde el que se sirve la web. |
| `Database__ConnectionString` | Base de la **plataforma**, no la del ERP. |
| `Seguridad__ClaveFirma` | JWT; distinta por entorno. |
| `Correo__*` | Enviar correo; dejar `Correo__Habilitado=false` hasta validar SMTP. |
| `PROXY_MODE` | `traefik` (default) o `nginx`. En modo nginx el pipeline levanta y comprueba el contenedor `proxy` al final. |
| `TRAEFIK_MODE` | `ip` en staging (sin dominio) o `dominio` en producción. |
| `TRAEFIK_IP`, `TRAEFIK_RULE_API`, `TRAEFIK_RULE_WEB` | Enrutamiento por IP: una sola IP, API bajo `/api` y `/health`, web en `/`. |

### Staging por IP (sin dominio)

La plantilla de staging viene en `TRAEFIK_MODE=ip`. Traefik decide por `Host`, así que con una sola IP no puede haber dos routers con el mismo host: la API y la web comparten origen y se distinguen por path.

| Regla | Prioridad | Destino |
|---|---|---|
| ``Host(IP) && (PathPrefix(`/api`) \|\| Path(`/health`) \|\| Path(`/health/ready`))`` | 10 | API |
| `Host(IP)` | 1 | Web |

Traefik no quita el prefijo, y los controladores ya están en `/api/...`, así que no hace falta reescribir nada. `API_URL` y `Cors__Origenes__0` son la misma raíz HTTPS sin `/api`.

El certificado lo emite el resolver self-signed de Traefik (`CERT_RESOLVER=traefik`). Los probadores verán la advertencia de certificado la primera vez; se acepta una vez y sigue. Verificar desde fuera con `curl -k` (el `-k` es solo por el certificado self-signed):

```bash
curl -k https://IP_DEL_SERVIDOR/health/ready
curl -k https://IP_DEL_SERVIDOR/          # debe devolver el HTML de la SPA
```

Cuando tengas el dominio de staging, migrar sin tocar los workflows: comentar `TRAEFIK_IP`/`TRAEFIK_RULE_*`/prioridades, poner `TRAEFIK_MODE=dominio`, llenar `DOMAIN_NAME` y `DOMAIN_API`, cambiar `CERT_RESOLVER` al de tu Traefik y actualizar `API_URL` y CORS. Producción ya viene en modo `dominio` y el workflow rechaza `ip` allí.

## 4. Disparar y ver el resultado

```bash
git push origin develop-azapata   # → staging
git push origin main              # → producción (con reviewers)
```

En *Actions* se ve `Deploy ORKIN · Staging` / `Deploy ORKIN · Production` con un job `Backend · API` y otro `Frontend · Web`. Si el primero falla, el segundo no corre.

El rsync usa `--delete` pero excluye `/.env` y los compose generados en la raíz, así que el secreto sobrevive a los despliegues posteriores. El `.env` se reescribe en cada corrida desde el secreto de GitHub.

## 5. Comprobaciones manuales de salud

Staging:

```bash
cd /var/www/staging/orkin
docker compose -p orkin-staging -f docker-compose.yml ps

API=$(docker compose -p orkin-staging -f docker-compose.yml ps -q api)
WEB=$(docker compose -p orkin-staging -f docker-compose.yml ps -q web)

docker exec "$API" curl -fsS http://127.0.0.1:8080/health        # vivo
docker exec "$API" curl -fsS http://127.0.0.1:8080/health/ready  # vivo + base
docker exec "$WEB" curl -fsS http://127.0.0.1:8080/health        # web sirviendo
```

Producción: cambiar el directorio por `/var/www/prod/orkin` y el proyecto por `orkin-prod`.

Si `PROXY_MODE=nginx`, agregar `-f docker-compose.nginx.yml` a los comandos `docker compose` para ver también el servicio `proxy`. Las sondas internas de API y Web son idénticas en ambos modos.

Con Traefik, desde afuera. Staging por IP usa `-k` por el certificado self-signed; cuando pases a dominio con certificado real se quita:

```bash
curl -k https://IP_DEL_SERVIDOR/health/ready           # staging por IP
curl -fsS https://stg-api.orkin.example.com/health/ready  # staging por dominio
curl -fsS https://api.orkin.example.com/health/ready      # producción
```

## 6. Pasar a nginx más adelante

1. Cambiar `PROXY_MODE=nginx` en el ENV_FILE y actualizar el secreto de GitHub.
2. Ajustar `API_URL` al mismo origen que la web, **sin `/api`**, si se quiere evitar CORS (el proxy sirve `/api` y `/health` desde la API y el resto desde la web).
3. Volver a correr el workflow:Detecta el modo y agrega automáticamente `docker-compose.nginx.yml`.

`deploy/nginx/default.conf` termina en HTTP. Para HTTPS hay que poner un terminador TLS delante o migrar esa configuración a `listen 443` con certificados. No activar Traefik y nginx sobre el mismo dominio/puerto al mismo tiempo.

## 7. Correo

El pipeline no envía correos: `Correo__Habilitado=false` y `Notificaciones__HabilitadoJob=false` en ambas plantillas. Cuando se tengan credenciales SMTP válidas, se cambian esas variables en el ENV_FILE y se vuelve a correr el workflow; no hace falta recompilar.

El puerto `587` con STARTTLS responde; la autenticación con las credenciales probadas fue rechazada (`535 5.7.8`) y el puerto `25` no abre conexión desde la máquina de desarrollo. No habilitar el envío real hasta confirmar el mecanismo con el proveedor.

## 8. Rollback y logs

```bash
cd /var/www/staging/orkin
docker compose -p orkin-staging -f docker-compose.yml logs -f api
docker compose -p orkin-staging -f docker-compose.yml logs -f web
```

Para volver atrás, revertir el commit en la rama correspondiente y hacer push: el workflow reconstruye y levanta de nuevo. No editar a mano los archivos del directorio de destino: el siguiente deploy los sobrescribe.

## 9. Checklist de seguridad

- [ ] Los únicos archivos versionados son `*.env.example`, con valores ficticios.
- [ ] Los secrets `STAGING_ENV_FILE` y `PROD_ENV_FILE` están en GitHub, no en el repo.
- [ ] `.env` en el servidor tiene permiso `600`.
- [ ] La clave JWT es distinta en staging y producción.
- [ ] El volumen `dp-keys` se respalda: perderlo invalida las credenciales ERP cifradas.
- [ ] `Correo__Habilitado=false` hasta validar SMTP.
- [ ] Ningún workflow ejecuta migraciones contra `10.40.50.1`.
