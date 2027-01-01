/* =====================================================================
   Migración  : V0080__create_the_outbox
   Propósito  : La bandeja de salida (TD-41, FD-03): cada aviso se anota en la misma transacción que el cambio que lo causa y un
                trabajo de la API lo envía después. Guarda qué pasó y a qué pedido o cuenta, nunca direcciones ni textos.
   Rollback   : DROP VIEW dbo.VW_Purge_Outbox; DROP TABLE dbo.Outbox
   ===================================================================== */

CREATE TABLE dbo.Outbox (
  IDOutbox  BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Outbox PRIMARY KEY,
  Kind      NVARCHAR(40)         NOT NULL,
  Reference INT                  NOT NULL,
  CreatedAt DATETIME2(3)         NOT NULL CONSTRAINT DF_Outbox_CreatedAt DEFAULT SYSUTCDATETIME(),
  DueAt     DATETIME2(3)         NOT NULL CONSTRAINT DF_Outbox_DueAt DEFAULT SYSUTCDATETIME(),
  Attempts  INT                  NOT NULL CONSTRAINT DF_Outbox_Attempts DEFAULT 0,
  -- Cuándo dejó de estar pendiente, se haya enviado o descartado (LastError lo dice)
  SentAt    DATETIME2(3)         NULL,
  LastError NVARCHAR(200)        NULL
);
CREATE INDEX IX_Outbox_Pending ON dbo.Outbox (DueAt) WHERE SentAt IS NULL;
GO
-- Lo enviado se borra a los treinta días, a través de una vista, como las demás purgas (SEC-11)
CREATE VIEW dbo.VW_Purge_Outbox
AS
  SELECT IDOutbox, SentAt FROM dbo.Outbox WHERE SentAt < DATEADD(DAY, -30, SYSUTCDATETIME());
GO
GRANT SELECT, INSERT ON dbo.Outbox TO shopcart_writer;
GRANT UPDATE (DueAt, Attempts, SentAt, LastError) ON dbo.Outbox TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_Outbox TO shopcart_writer;
