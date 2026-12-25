/* =====================================================================
   Objeto   : dbo.SP_Users_GetTokenState
   Version  : 1.0.0
   Cambio   : Primera versión: el estado de una cuenta que Express comprueba antes de aceptar un token de acceso (el backend .NET lee
              las mismas columnas). Se retira con Express.
   Autor    : Equipo ShopCart   Fecha: 2026-12-25
   Compat   : Nueva. Sin fila si la cuenta no existe.
   ===================================================================== */
CREATE OR ALTER PROCEDURE dbo.SP_Users_GetTokenState
  @IDUser INT
AS
BEGIN
  SET NOCOUNT ON;

  SELECT IsActive, TokenVersion FROM dbo.Users WHERE IDUser = @IDUser;
END;
GO
