/*
  Firmas configurables de los reportes (grupo "Reportes").

  Ejecutar en la base de plataforma:
    - staging:    SINCOERPORKIN_TST
    - production: SINCOERPORKIN
  NUNCA en FUMIPLAGA / FUMIPLAGA_TST: el ERP es de solo lectura.

  La API siembra estas filas desde scripts/seed/dbo.ParametroGeneral.json, pero
  staging y produccion arrancan con RUN_SEED=false. Este script las agrega a una
  base existente y es idempotente: si la clave ya existe no toca el valor que el
  administrador haya configurado.

  Valor NULL = usar la firma que trae el ERP (dbo.vvTipodeDocumentosFirma,
  CODIGO = '0003'). La API compara el cargo del ERP sin acentos ni mayusculas:
  "ELABORADO POR" y "ENTREGADOR POR" son las dos firmas ajustables.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

DECLARE @TipoTexto TINYINT = (
    SELECT Id FROM dbo.TipoDatoParametroCatalogo WHERE Codigo = 'TEXTO');

IF @TipoTexto IS NULL
    THROW 50000, 'Falta el tipo de dato TEXTO en dbo.TipoDatoParametroCatalogo.', 1;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.ParametroGeneral WHERE Nombre = 'REPORTES.FIRMA_ELABORADO_POR')
    INSERT dbo.ParametroGeneral
        (Nombre, Descripcion, Valor, TipoDato, Grupo, Orden, EsSistema, EsSecreto)
    VALUES
        ('REPORTES.FIRMA_ELABORADO_POR',
         'Nombre de quien elabora, impreso en las firmas de los reportes. Vacio = se usa el nombre que trae Softland en vvTipodeDocumentosFirma (documento 0003).',
         NULL, @TipoTexto, 'Reportes', 1, 1, 0);

IF NOT EXISTS (SELECT 1 FROM dbo.ParametroGeneral WHERE Nombre = 'REPORTES.FIRMA_ELABORADO_POR_CARGO')
    INSERT dbo.ParametroGeneral
        (Nombre, Descripcion, Valor, TipoDato, Grupo, Orden, EsSistema, EsSecreto)
    VALUES
        ('REPORTES.FIRMA_ELABORADO_POR_CARGO',
         'Cargo que se imprime bajo el nombre de quien elabora. Vacio = se usa el cargo de Softland.',
         NULL, @TipoTexto, 'Reportes', 2, 1, 0);

IF NOT EXISTS (SELECT 1 FROM dbo.ParametroGeneral WHERE Nombre = 'REPORTES.FIRMA_ENTREGADO_POR')
    INSERT dbo.ParametroGeneral
        (Nombre, Descripcion, Valor, TipoDato, Grupo, Orden, EsSistema, EsSecreto)
    VALUES
        ('REPORTES.FIRMA_ENTREGADO_POR',
         'Nombre de quien entrega, impreso en las firmas de los reportes. Vacio = se usa el nombre que trae Softland en vvTipodeDocumentosFirma (documento 0003).',
         NULL, @TipoTexto, 'Reportes', 3, 1, 0);

IF NOT EXISTS (SELECT 1 FROM dbo.ParametroGeneral WHERE Nombre = 'REPORTES.FIRMA_ENTREGADO_POR_CARGO')
    INSERT dbo.ParametroGeneral
        (Nombre, Descripcion, Valor, TipoDato, Grupo, Orden, EsSistema, EsSecreto)
    VALUES
        ('REPORTES.FIRMA_ENTREGADO_POR_CARGO',
         'Cargo que se imprime bajo el nombre de quien entrega. Vacio = se usa el cargo de Softland.',
         NULL, @TipoTexto, 'Reportes', 4, 1, 0);

COMMIT TRANSACTION;
GO

SELECT Nombre, Valor, Grupo, Orden
FROM dbo.ParametroGeneral
WHERE Nombre LIKE 'REPORTES.FIRMA%'
ORDER BY Orden;
GO
