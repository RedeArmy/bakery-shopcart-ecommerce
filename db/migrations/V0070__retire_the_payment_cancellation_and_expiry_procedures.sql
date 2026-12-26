/* =====================================================================
   Migración  : V0070__retire_the_payment_cancellation_and_expiry_procedures
   Propósito  : El backend .NET cobra, revisa, reembolsa, cancela y vence los pedidos; nadie más llamaba a estos procedimientos
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ApproveDeposit;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_RejectDeposit;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ConfirmCash;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ConfirmPayment;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_RegisterOrphanPayment;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_RegisterProof;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_CreateDepositAttempt;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ExpirePending;
DROP PROCEDURE IF EXISTS dbo.SP_Orders_CancelPending;
DROP PROCEDURE IF EXISTS dbo.SP_Refunds_Mark;
DROP PROCEDURE IF EXISTS dbo.SP_Refunds_List;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_GetByOrder;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ListCash;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ListPendingDeposits;
DROP PROCEDURE IF EXISTS dbo.SP_BankAccounts_List;
DROP PROCEDURE IF EXISTS dbo.SP_Jobs_ExpirePayments;
DROP PROCEDURE IF EXISTS dbo.SP_Inventory_ReleaseExpiredReservations;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_GetProof;

GO
UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (
  N'SP_Payments_ApproveDeposit',
  N'SP_Payments_RejectDeposit',
  N'SP_Payments_ConfirmCash',
  N'SP_Payments_ConfirmPayment',
  N'SP_Payments_RegisterOrphanPayment',
  N'SP_Payments_RegisterProof',
  N'SP_Payments_CreateDepositAttempt',
  N'SP_Payments_ExpirePending',
  N'SP_Orders_CancelPending',
  N'SP_Refunds_Mark',
  N'SP_Refunds_List',
  N'SP_Payments_GetByOrder',
  N'SP_Payments_ListCash',
  N'SP_Payments_ListPendingDeposits',
  N'SP_BankAccounts_List',
  N'SP_Jobs_ExpirePayments',
  N'SP_Inventory_ReleaseExpiredReservations',
  N'SP_Payments_GetProof') AND IsCurrent = 1;
GO
