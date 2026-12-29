/* =====================================================================
   Migración  : V0075__create_the_shared_rate_limit_windows
   Propósito  : Las réplicas del backend .NET comparten los contadores de las rutas sensibles (ADR-0010)
   Rollback   : DROP TABLE dbo.RateLimitWindows;
   ===================================================================== */
CREATE TABLE dbo.RateLimitWindows
(
  KeyHash BINARY(32)   NOT NULL,
  Hits    INT          NOT NULL,
  ResetAt DATETIME2(3) NOT NULL,
  CONSTRAINT PK_RateLimitWindows PRIMARY KEY CLUSTERED (KeyHash),
  CONSTRAINT CK_RateLimitWindows_Hits CHECK (Hits > 0)
);
GO
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.RateLimitWindows TO shopcart_writer;
GO
