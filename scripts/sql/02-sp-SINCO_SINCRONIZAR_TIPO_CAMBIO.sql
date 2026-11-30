/*
  Sincroniza dbo.TipoCambio desde dbo.vvTipoCambioSoftland.

  Se crea en la base de plataforma (SINCOERPORKIN_TST en staging,
  SINCOERPORKIN en produccion). Requiere haber ejecutado antes 01-vista-*.sql.

  Parametros:
    @SoloUltimo = 1 (default) -> upsert solo del ultimo registro (el "ultimo
                                 registrado" que pidio negocio).
    @SoloUltimo = 0           -> upsert de todo el historico visible en la vista.
                                 Recomendado la primera vez: el motor aplica la
                                 regla H-01 (ultimo valor con fecha <= la de la
                                 cotizacion) y una sola fila no alcanza para
                                 cotizar fechas anteriores.
    @ErpConexionId = NULL     -> se toma la conexion ERP activa, si existe.
                                 La API puede pasarla explicitamente.

  La salida es una fila con Insertados / Actualizados / Omitidos y la ultima
  fecha y valor ya guardados. Esa es la forma en que la API mostrara el
  resultado en pantalla, igual que los SP de reportes.
*/
SET NOCOUNT ON;

-- Fuente unica. Si ya existe (instalacion nueva la trae en la semilla), no se
-- toca; si no, se crea como fila de sistema (EsSembrado = 0) para que la
-- semilla no intente reclamarla despues.
DECLARE @FuenteSoftland tinyint;

IF NOT EXISTS (SELECT 1 FROM dbo.FuenteTipoCambioCatalogo WHERE Codigo = N'SOFTLAND')
BEGIN
    INSERT dbo.FuenteTipoCambioCatalogo (Codigo, Nombre, Descripcion, Orden, EsActivo, EsSembrado)
    VALUES (N'SOFTLAND', N'Softland / FUMIPLAGA',
            N'Tasa oficial (OFIC) de FMP.TIPO_CAMBIO_HIST, leida desde la base de plataforma.',
            CAST(1 AS tinyint), 1, 0);

    SET @FuenteSoftland = CONVERT(tinyint, SCOPE_IDENTITY());
END
ELSE
BEGIN
    SELECT @FuenteSoftland = Id
    FROM dbo.FuenteTipoCambioCatalogo
    WHERE Codigo = N'SOFTLAND';
END

-- Ya no se captura a mano, no viene del Banco Central y no hay API externa.
UPDATE dbo.FuenteTipoCambioCatalogo
   SET EsActivo = 0
 WHERE Codigo IN (N'MANUAL', N'BANCO_CENTRAL', N'API_EXTERNA');

UPDATE dbo.FuenteTipoCambioCatalogo
   SET EsActivo = 1
 WHERE Id = @FuenteSoftland;

UPDATE dbo.ParametroGeneral
   SET Valor = N'SOFTLAND',
       Descripcion = N'Codigo de dbo.FuenteTipoCambioCatalogo. Unica fuente vigente: SOFTLAND.'
 WHERE Nombre = N'TIPO_CAMBIO.FUENTE_PREDETERMINADA';

-- Las filas historicas de otras fuentes no deben competir con Softland en
-- ObtenerVigenteAsync (que filtra por IsActive, no por fuente). Baja logica,
-- nunca DELETE: las cotizaciones que las usaron conservan su referencia.
UPDATE tc
   SET IsActive = 0,
       UpdatedAt = SYSUTCDATETIME()
  FROM dbo.TipoCambio AS tc
 WHERE tc.Fuente <> @FuenteSoftland
   AND tc.IsActive = 1;
GO

CREATE OR ALTER PROCEDURE dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO
    @SoloUltimo bit = 1,
    @ErpConexionId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF OBJECT_ID(N'tempdb..#LoteTipoCambio', N'U') IS NOT NULL
        DROP TABLE #LoteTipoCambio;

    DECLARE @FuenteId tinyint;
    DECLARE @OrigenDatoId tinyint;
    DECLARE @ConexionId uniqueidentifier = @ErpConexionId;
    DECLARE @Insertados int = 0;
    DECLARE @Actualizados int = 0;
    DECLARE @Omitidos int = 0;
    DECLARE @Acciones TABLE (Accion nvarchar(10));

    SELECT @FuenteId = Id
      FROM dbo.FuenteTipoCambioCatalogo
     WHERE Codigo = N'SOFTLAND'
       AND EsActivo = 1;

    IF @FuenteId IS NULL
    BEGIN
        RAISERROR(N'No existe la fuente activa SOFTLAND. Ejecute primero el bloque de catalogos de este script.', 16, 1);
        RETURN;
    END;

    SELECT @OrigenDatoId = Id
      FROM dbo.OrigenDatoCatalogo
     WHERE Codigo = N'ERP';

    IF @OrigenDatoId IS NULL
    BEGIN
        RAISERROR(N'No existe el origen de dato ERP en dbo.OrigenDatoCatalogo. Corra la semilla de catalogos.', 16, 1);
        RETURN;
    END;

    IF @ConexionId IS NULL
    BEGIN
        SELECT TOP (1) @ConexionId = c.Id
          FROM int.ErpConexion AS c
         WHERE c.IsActive = 1
           AND c.Estado = 3
         ORDER BY c.CreatedAt;
    END;

    BEGIN TRY
        BEGIN TRAN;

        -- Hash estable por fecha/valor para no reescribir lo que no cambio.
        ;WITH Normalizado AS
        (
            SELECT
                v.Fecha,
                v.Valor,
                v.CodigoExterno,
                HASHBYTES(N'SHA2_256',
                          CONVERT(varchar(10), v.Fecha, 23)
                          + N'|'
                          + CONVERT(varchar(40), v.Valor)) AS HashContenido
            FROM dbo.vvTipoCambioSoftland AS v
        ),
        Numerado AS
        (
            SELECT n.*,
                   ROW_NUMBER() OVER (ORDER BY n.Fecha DESC) AS OrdenFecha
            FROM Normalizado AS n
        )
        ,ConEstado AS
        (
            -- Cambio = 1 significa que hay que insertar o reescribir la fila.
            SELECT
                n.Fecha,
                n.Valor,
                n.CodigoExterno,
                n.HashContenido,
                CASE WHEN tc.Id IS NULL
                       OR tc.HashContenido IS NULL
                       OR tc.HashContenido <> n.HashContenido
                       OR tc.IsActive = 0
                     THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS Cambio,
                n.OrdenFecha
            FROM Numerado AS n
            LEFT JOIN dbo.TipoCambio AS tc
              ON tc.Fecha = n.Fecha
             AND tc.Fuente = @FuenteId
        )
        SELECT Fecha, Valor, CodigoExterno, HashContenido, Cambio
          INTO #LoteTipoCambio
          FROM ConEstado
         WHERE @SoloUltimo = 0
            OR OrdenFecha = 1;

        SELECT @Omitidos = COUNT(*) FROM #LoteTipoCambio WHERE Cambio = 0;

        -- Una sola rama WHEN MATCHED: SQL Server no permite dos UPDATE en un MERGE
        -- (error 10714). Las filas sin cambios quedan fuera de esa rama.
        MERGE dbo.TipoCambio AS destino
        USING #LoteTipoCambio AS origen
           ON destino.Fecha = origen.Fecha
          AND destino.Fuente = @FuenteId
        WHEN MATCHED AND origen.Cambio = 1
        THEN UPDATE SET
             Valor = origen.Valor,
             HashContenido = origen.HashContenido,
             CodigoExterno = origen.CodigoExterno,
             OrigenDatoId = @OrigenDatoId,
             ErpConexionId = @ConexionId,
             IsActive = 1,
             UltimaSyncUtc = SYSUTCDATETIME(),
             UpdatedAt = SYSUTCDATETIME(),
             UpdatedBy = NULL
        WHEN NOT MATCHED BY TARGET
        THEN INSERT (Fecha, Valor, Fuente, OrigenDatoId, ErpConexionId,
                     CodigoExterno, HashContenido, UltimaSyncUtc,
                     CreatedAt, UpdatedAt, IsActive)
             VALUES (origen.Fecha, origen.Valor, @FuenteId,
                     @OrigenDatoId, @ConexionId, origen.CodigoExterno,
                     origen.HashContenido, SYSUTCDATETIME(),
                     SYSUTCDATETIME(), SYSUTCDATETIME(), 1)
        OUTPUT $action INTO @Acciones;

        SELECT @Insertados = COUNT(*) FROM @Acciones WHERE Accion = N'INSERT';
        SELECT @Actualizados = COUNT(*) FROM @Acciones WHERE Accion = N'UPDATE';

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0
            ROLLBACK TRAN;
        THROW;
    END CATCH;

    -- Siempre devuelve una fila, aunque la tabla estuviera vacia: la API lee
    -- los cuatro contadores incluso cuando no hubo datos que sincronizar.
    DECLARE @UltimaFecha date;
    DECLARE @UltimoValor decimal(18,6);

    SELECT TOP (1)
        @UltimaFecha = tc.Fecha,
        @UltimoValor = tc.Valor
    FROM dbo.TipoCambio AS tc
    WHERE tc.Fuente = @FuenteId
      AND tc.IsActive = 1
    ORDER BY tc.Fecha DESC;

    SELECT
        @Insertados AS Insertados,
        @Actualizados AS Actualizados,
        @Omitidos AS Omitidos,
        @UltimaFecha AS UltimaFecha,
        @UltimoValor AS UltimoValor;
END;
GO

-- Verificacion (primera corrida, historico completo):
--   EXEC dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO @SoloUltimo = 0;
-- Corridas posteriores:
--   EXEC dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO @SoloUltimo = 1;
-- Debe devolver UltimaFecha = 2026-09-01 y UltimoValor = 36.624300.
