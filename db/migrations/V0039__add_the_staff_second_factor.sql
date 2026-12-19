/* =====================================================================
   Migración : V0039__add_the_staff_second_factor
   Cambio    : El segundo factor del personal (contraseña de un solo uso por tiempo, TOTP). dbo.UserSecondFactors guarda, por
               cuenta, el secreto cifrado por la aplicación (nunca en claro), cuándo se confirmó y el último paso de tiempo
               aceptado (un código sirve una sola vez). dbo.RecoveryCodes guarda el resumen de los códigos de recuperación, que
               se muestran una vez y se gastan una vez. Concede a shopcart_writer lo justo para leer, insertar y marcar el uso.
   Forward   : Solo agrega dos tablas vacías y sus permisos; ninguna cuenta existente cambia. Quién debe usarlo lo decide el
               código (Operator y Administrator), no la base de datos.
   Riesgo    : Un volcado de la base de datos entrega los secretos cifrados, no los secretos: sin la clave de la aplicación
               (MFA_ENCRYPTION_KEY) no sirven. UPDATE se concede por columna y no hay DELETE: reiniciar el segundo factor de una
               cuenta es una operación de quien administra la base (docs/operations/runbook.md), no de la aplicación.
   Rollback  : REVOKE de lo concedido y DROP de las dos tablas.
   ===================================================================== */

CREATE TABLE dbo.UserSecondFactors (
  IDUser      INT           NOT NULL CONSTRAINT PK_UserSecondFactors PRIMARY KEY CONSTRAINT FK_UserSecondFactors_Users REFERENCES dbo.Users (IDUser),
  -- Cifrado con AES-GCM por la aplicación: nonce, etiqueta y texto cifrado juntos
  Secret      VARBINARY(128) NOT NULL,
  -- Mientras es NULL el secreto está a medias: se mostró, pero nadie ha probado un código con él
  ConfirmedAt DATETIME2(3)  NULL,
  -- El último paso de 30 segundos aceptado: un código ya usado, o uno anterior, no vuelve a valer
  LastStep    BIGINT        NULL,
  CreatedAt   DATETIME2(3)  NOT NULL CONSTRAINT DF_UserSecondFactors_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE TABLE dbo.RecoveryCodes (
  IDRecoveryCode INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RecoveryCodes PRIMARY KEY,
  IDUser         INT               NOT NULL CONSTRAINT FK_RecoveryCodes_Users REFERENCES dbo.Users (IDUser),
  -- Solo se guarda el resumen: el código completo se muestra una vez
  CodeHash       CHAR(64)          NOT NULL CONSTRAINT UQ_RecoveryCodes_CodeHash UNIQUE,
  UsedAt         DATETIME2(3)      NULL,
  CreatedAt      DATETIME2(3)      NOT NULL CONSTRAINT DF_RecoveryCodes_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE INDEX IX_RecoveryCodes_User ON dbo.RecoveryCodes (IDUser);
GO

GRANT SELECT, INSERT ON dbo.UserSecondFactors TO shopcart_writer;
GRANT UPDATE (Secret, ConfirmedAt, LastStep, CreatedAt) ON dbo.UserSecondFactors TO shopcart_writer;
GRANT SELECT, INSERT ON dbo.RecoveryCodes TO shopcart_writer;
GRANT UPDATE (UsedAt) ON dbo.RecoveryCodes TO shopcart_writer;
GO
