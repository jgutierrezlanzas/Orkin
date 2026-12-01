# Tipo de cambio desde Softland

Scripts DDL que se ejecutan **a mano** en la base de plataforma:
`SINCOERPORKIN_TST` (staging) y `SINCOERPORKIN` (producción). Nunca se ejecutan
contra `FUMIPLAGA`: el usuario del ERP es de solo lectura.

## Orden

1. `01-vista-vvTipoCambioSoftland.sql` — cambiar `@BD_SOFTLAND` a
   `FUMIPLAGA_TST` en staging y a `FUMIPLAGA` en producción. Crea
   `dbo.vvTipoCambioSoftland` (solo lectura, tipo `OFIC`, deduplicado por fecha).
2. `02-sp-SINCO_SINCRONIZAR_TIPO_CAMBIO.sql` — asegura la fuente `SOFTLAND`,
   desactiva `MANUAL`/`BANCO_CENTRAL`/`API_EXTERNA`, crea
   `dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO`.

No hay migración de EF para esto: la API **no crea** la vista ni el SP. Si
faltan, los endpoints responden un error accionable, no un 500 opaco.

## Carga automática

Executar los dos scripts es la **única** intervención manual, y es un paso de
despliegue, no de uso. La API corre `SINCO_SINCRONIZAR_TIPO_CAMBIO` sola:

- Al arrancar, **antes de abrir Kestrel**, con `@SoloUltimo = 0` (histórico
  completo, necesario para la regla H-01). El SP es idempotente: lo que no
  cambió se cuenta en `Omitidos` y no se reescribe.
- Después, cada hora con `@SoloUltimo = 1` (último registrado). El intervalo
  se puede ajustar con `TipoCambio__IntervaloMinutos` (1–1440, default 60)
  sin recompilar.

No hay botón de "Sincronizar" en la UI ni tarea que quien cotiza deba hacer.
Si faltan la vista o el SP, el job registra una advertencia y sigue intentando;
la API no cae y el formulario muestra la tasa leyendo la vista directamente.

Si se quiere verificar a mano, el resultado esperado con los datos actuales de
`FUMIPLAGA_TST` es `UltimaFecha = 2026-09-01`, `UltimoValor = 36.624300`:

```sql
EXEC dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO @SoloUltimo = 0;
```

## Contrato que consume la API

```sql
SELECT ... FROM dbo.vvTipoCambioSoftland ORDER BY Fecha DESC;

EXEC dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO @SoloUltimo = @SoloUltimo,
                                       @ErpConexionId = @ErpConexionId;
```

Ambos se ejecutan con `ILectorSql` (la misma conexión de la plataforma), sin
credenciales nuevas y sin tocar `int.ErpConexion.ContrasenaCifrada`.

Endpoints de la API:

- `GET /api/catalogos/tipos-cambio/softland` → filas de la vista (diagnóstico;
  la UI de cotización la usa solo como respaldo).
- `POST /api/catalogos/tipos-cambio/sincronizar?soloUltimo=true` → fuerza una
  corrida del SP (`CATALOGOS.EDITAR`). Es un herramienta de diagnóstico, no un
  paso del flujo normal: el job ya lo hace automáticamente.

Si la vista o el SP no existen, responden `503 SINCRONIZACION_NO_DISPONIBLE`
con el mensaje de qué scripts ejecutar. El alta y la edición manual
(`POST`/`PUT /api/catalogos/tipos-cambio`) y el modal de la UI se retiraron:
Softland es la única fuente. Si no hay tipo de cambio para calcular,
`/api/cotizaciones/calcular` devuelve `422 CALCULO_INVALIDO` con la acción a
tomar, en vez de un `500`.

## Permisos

La vista lee otra base. Si `cross db ownership chaining` está desactivado
(valor por defecto), el login con el que la API abre
`Database__ConnectionString` necesita `SELECT` directo sobre las dos tablas de
Softland. Es un permiso de **solo lectura**, se ejecuta dentro de
`FUMIPLAGA_TST` / `FUMIPLAGA` y no crea ni modifica nada en el ERP:

```sql
GRANT SELECT ON [FMP].[TIPO_CAMBIO_HIST] TO [<login_de_la_api>];
GRANT SELECT ON [FMP].[TIPO_CAMBIO] TO [<login_de_la_api>];
```

## Corrección puntual del administrador inicial

`99-corregir-correo-admin-inicial.sql` no forma parte del despliegue de tipo de
cambio: se ejecuta una sola vez si el administrador se creó con `ADMIN_EMAIL`
mal escrito. Corrige `seg.Usuario.UserName`/`Email` (y sus normalizados) y
reescribe el destinatario de las notificaciones aún `PENDIENTE` dirigidas al
correo equivocado. Después hay que cerrar sesión y volver a entrar con el correo
corregido, porque los permisos viajan en el JWT emitido al login.

Sin ese grant la vista se crea bien, pero la API recibe
`The SELECT permission was denied on the object 'TIPO_CAMBIO_HIST'` al consultarla.

## Firmas configurables de los reportes

`03-parametros-firmas-reportes.sql` agrega a `dbo.ParametroGeneral` las cuatro
claves del grupo «Reportes»:

- `REPORTES.FIRMA_ELABORADO_POR` y `..._CARGO`
- `REPORTES.FIRMA_ENTREGADO_POR` y `..._CARGO`

Es idempotente y se ejecuta una sola vez en bases que ya existen, porque staging
y producción arrancan con `RUN_SEED=false` y las filas del seed no se aplican
solas. Con el valor vacío la API imprime el nombre y el cargo de
`dbo.vvTipodeDocumentosFirma` (documento `0003`); con un valor configurado lo
reemplaza. Si el nombre está configurado y el ERP no trae esa firma, la API la
agrega. El cambio se ve al guardar en Administración porque el controlador
invalida la caché de parámetros.

## Precauciones

- La columna de fuente en la tabla se llama `Fuente` (la propiedad C# es
  `FuenteId`) y el índice único es `UX_TipoCambio_Fecha_Fuente (Fecha, Fuente)`.
- `NEWSEQUENTIALID()` solo es válido como DEFAULT: el `INSERT` del SP omite
  `Id` y deja que la columna lo genere.
- El SP escribe en `dbo.TipoCambio` con SQL crudo, así que no pasa por el
  `AuditSaveChangesInterceptor`. La trazabilidad queda en `UltimaSyncUtc` y en
  `OrigenDatoId = ERP`, no en `aud.RegistroAuditoria`.
- `HashContenido` se calcula con `HASHBYTES('SHA2_256', fecha|valor)`. Si más
  adelante se vuelve a usar el cargador C#, su hash debe usar la misma
  normalización o se contará como "actualizado" en cada corrida.
- Baja lógica, nunca `DELETE`: las cotizaciones que usaron una fila antigua
  conservan su `TipoCambioId`.
