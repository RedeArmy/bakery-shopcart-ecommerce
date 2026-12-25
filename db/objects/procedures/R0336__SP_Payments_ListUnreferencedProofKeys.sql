/* =====================================================================
   Objeto   : dbo.SP_Payments_ListUnreferencedProofKeys
   Version  : 1.0.0
   Cambio   : Primera versión: de las claves de archivo que se le dan, cuáles no respalda ningún comprobante
   Autor    : Equipo ShopCart   Fecha: 2026-12-25
   Compat   : Nueva. La usa el trabajo que borra los archivos huérfanos (ADR-0018): @Keys es un arreglo JSON de claves y
              devuelve una fila por cada una que no está en PaymentProofs. Errores: 50400 si no es un arreglo JSON.
   ===================================================================== */
CREATE OR ALTER PROCEDURE dbo.SP_Payments_ListUnreferencedProofKeys
  @Keys NVARCHAR(MAX)
AS
BEGIN
  SET NOCOUNT ON;

  -- Ante la duda no se responde nada: quien pregunta borra lo que se le devuelve
  IF ISNULL(ISJSON(@Keys), 0) = 0 OR LEFT(LTRIM(@Keys), 1) <> N'['
    THROW 50400, 'Keys must be a JSON array.', 1;

  SELECT StorageKey = CAST(k.[value] AS NVARCHAR(100))
  FROM OPENJSON(@Keys) AS k
  WHERE NOT EXISTS (SELECT 1 FROM dbo.PaymentProofs AS pr WHERE pr.StorageKey = CAST(k.[value] AS NVARCHAR(100)));
END;
GO
