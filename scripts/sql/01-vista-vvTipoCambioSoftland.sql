/*
  Vista de SOLO LECTURA sobre el historico de tipos de cambio de Softland.

  Se crea en la base de plataforma (SINCOERPORKIN_TST en staging,
  SINCOERPORKIN en produccion), nunca en FUMIPLAGA: el usuario del ERP es de
  solo lectura y no debe crearse ningun objeto ahi.

  Antes de ejecutar, cambiar @BD_SOFTLAND segun el entorno:
    staging    = FUMIPLAGA_TST
    produccion = FUMIPLAGA

  La vista entrega el historico filtrado (tipo OFIC, monto > 0, fecha <= hoy)
  y deduplicado por fecha. El SP 02 decide si toma solo el ultimo registro o
  el historico completo.
*/
SET NOCOUNT ON;

DECLARE @BD_SOFTLAND sysname = N'FUMIPLAGA_TST';

-- Preflight: si esto falla, el nombre de la base o los permisos estan mal.
-- Solo lectura: no escribe nada en Softland.
DECLARE @Preflight nvarchar(max) =
    N'SELECT TOP (5) TIPO_CAMBIO, FECHA, MONTO FROM '
    + QUOTENAME(@BD_SOFTLAND) + N'.[FMP].[TIPO_CAMBIO_HIST] ORDER BY FECHA DESC;';
EXEC sys.sp_executesql @Preflight;

DECLARE @Sql nvarchar(max) = N'
CREATE OR ALTER VIEW dbo.vvTipoCambioSoftland
AS
WITH Historico AS
(
    SELECT
        ROW_NUMBER() OVER
        (
            PARTITION BY CAST(h.FECHA AS date)
            ORDER BY h.RecordDate DESC, h.CreateDate DESC, h.RowPointer DESC
        ) AS OrdenFecha,
        h.TIPO_CAMBIO AS CodigoTipoCambio,
        t.DESCRIPCION AS DescripcionTipoCambio,
        CAST(h.FECHA AS date) AS Fecha,
        CAST(h.MONTO AS decimal(18,6)) AS Valor,
        h.USUARIO AS UsuarioSoftland,
        h.RowPointer AS RowPointerSoftland
    FROM ' + QUOTENAME(@BD_SOFTLAND) + N'.[FMP].[TIPO_CAMBIO_HIST] AS h
    LEFT JOIN ' + QUOTENAME(@BD_SOFTLAND) + N'.[FMP].[TIPO_CAMBIO] AS t
        ON t.TIPO_CAMBIO = h.TIPO_CAMBIO
    WHERE h.TIPO_CAMBIO = ''OFIC''
      AND h.MONTO > 0
      AND CAST(h.FECHA AS date) <= CAST(GETDATE() AS date)
)
SELECT
    CodigoTipoCambio,
    DescripcionTipoCambio,
    Fecha,
    Valor,
    CONVERT(char(10), Fecha, 23) AS CodigoExterno,
    UsuarioSoftland,
    RowPointerSoftland
FROM Historico
WHERE OrdenFecha = 1;
';
EXEC sys.sp_executesql @Sql;
GO

-- Verificacion: debe devolver 2026-09-01 / 36.624300 como fila mas reciente.
SELECT TOP (10) CodigoTipoCambio, DescripcionTipoCambio, Fecha, Valor, CodigoExterno
FROM dbo.vvTipoCambioSoftland
ORDER BY Fecha DESC;
