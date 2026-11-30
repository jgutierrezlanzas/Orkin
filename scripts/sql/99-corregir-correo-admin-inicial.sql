/* ---------------------------------------------------------------------------
   Corrección puntual: administrador inicial creado con ADMIN_EMAIL mal escrito.

   Ejecutar en la base de plataforma:
     - staging:    SINCOERPORKIN_TST
     - production: SINCOERPORKIN
   NUNCA en FUMIPLAGA / FUMIPLAGA_TST: el ERP es de solo lectura.

   Qué corrige:
     1. seg.Usuario: UserName y Email (y sus columnas normalizadas de Identity),
        porque ADMIN_EMAIL se usa para ambos al crear el administrador inicial.
     2. dbo.NotificacionEnviada: las solicitudes aún PENDIENTE dirigidas al correo
        mal escrito. Reenviar no recalcula el destinatario; si no se corrige acá,
        el administrador arreglado no verá esas aprobaciones en su bandeja.

   No toca PasswordHash, SecurityStamp, roles ni permisos. Después de ejecutarlo
   hay que cerrar sesión y entrar con el correo nuevo; los permisos viajan en el
   JWT emitido al hacer login.

   También conviene corregir ADMIN_EMAIL en el secret STAGING_API_ENV_FILE (o
   PROD_API_ENV_FILE). Con CREATE_ADMIN_USER=false ya no se usa, pero queda
   correcto si alguna vez se reinstala con la tabla de usuarios vacía.
   --------------------------------------------------------------------------- */

SET NOCOUNT ON;

DECLARE @Anterior nvarchar(256) = N'admin@fumipaga.com';
DECLARE @Nuevo    nvarchar(256) = N'admin@fumiplaga.com';
DECLARE @Id       uniqueidentifier;

SELECT TOP (1) @Id = Id
FROM seg.Usuario
WHERE EsUsuarioSistema = 1
  AND (LOWER(UserName) = LOWER(@Anterior) OR LOWER(Email) = LOWER(@Anterior));

IF @Id IS NULL
BEGIN
    RAISERROR(N'No existe ningún usuario con esa cuenta/correo anterior. No se cambió nada.', 16, 1);
    RETURN;
END;

IF EXISTS
(
    SELECT 1
    FROM seg.Usuario
    WHERE Id <> @Id
      AND (LOWER(UserName) = LOWER(@Nuevo) OR LOWER(Email) = LOWER(@Nuevo))
)
BEGIN
    RAISERROR(N'Ya existe otro usuario con la cuenta/correo nuevo. No se cambió nada.', 16, 1);
    RETURN;
END;

BEGIN TRY
    BEGIN TRAN;

    UPDATE seg.Usuario
       SET UserName           = @Nuevo,
           NormalizedUserName = UPPER(@Nuevo),
           Email              = @Nuevo,
           NormalizedEmail    = UPPER(@Nuevo),
           EmailConfirmed     = 1,
           UpdatedAt          = SYSUTCDATETIME()
     WHERE Id = @Id;

    UPDATE n
       SET Destinatario = @Nuevo
    FROM dbo.NotificacionEnviada n
    INNER JOIN dbo.EstadoNotificacionCatalogo e ON e.Id = n.Estado
    WHERE e.Codigo = 'PENDIENTE'
      AND LOWER(n.Destinatario) = LOWER(@Anterior);

    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK;
    THROW;
END CATCH;

SELECT Id, UserName, NormalizedUserName, Email, NormalizedEmail
FROM seg.Usuario
WHERE Id = @Id;

SELECT Id, Destinatario, Estado, Intentos, Error
FROM dbo.NotificacionEnviada
WHERE LOWER(Destinatario) = LOWER(@Nuevo)
ORDER BY CreatedAt DESC;
