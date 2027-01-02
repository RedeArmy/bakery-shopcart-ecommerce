/* =====================================================================
   Migración  : V0086__record_the_accepted_terms
   Propósito  : Guardar qué versión de los términos aceptó cada quien, al registrarse o al confirmar un pedido (TD-44). La cuenta de
                la aplicación solo puede añadir y leer: una aceptación no se corrige ni se borra.
   Rollback   : DROP TABLE dbo.PolicyAcceptances
   ===================================================================== */

CREATE TABLE dbo.PolicyAcceptances (
  IDAcceptance BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PolicyAcceptances PRIMARY KEY,
  IDUser       INT          NOT NULL CONSTRAINT FK_PolicyAcceptances_Users REFERENCES dbo.Users (IDUser) ON DELETE CASCADE,
  -- Nulo cuando la aceptación es la del registro
  IDOrder      INT          NULL CONSTRAINT FK_PolicyAcceptances_Orders REFERENCES dbo.Orders (IDOrder) ON DELETE CASCADE,
  Version      NVARCHAR(10) NOT NULL,
  AcceptedAt   DATETIME2(3) NOT NULL CONSTRAINT DF_PolicyAcceptances_AcceptedAt DEFAULT SYSUTCDATETIME()
);
CREATE INDEX IX_PolicyAcceptances_User ON dbo.PolicyAcceptances (IDUser);
CREATE INDEX IX_PolicyAcceptances_Order ON dbo.PolicyAcceptances (IDOrder) WHERE IDOrder IS NOT NULL;
GO
GRANT SELECT, INSERT ON dbo.PolicyAcceptances TO shopcart_writer;
