/*
    Verification script — see what's in the transaction log
    before running the recovery tool.

    Run this after 01-setup-test-database.sql to confirm
    the log records are present and readable.
*/

USE SqlRowRecoverTest;
GO

-- Show all DML operations on dbo.Customers
PRINT 'DML operations in the transaction log for dbo.Customers:';
PRINT '';

SELECT
    [Current LSN],
    [Operation],
    [Context],
    [Transaction ID],
    [AllocUnitName],
    DATALENGTH([RowLog Contents 0]) AS [Contents0_Bytes],
    DATALENGTH([RowLog Contents 1]) AS [Contents1_Bytes],
    [Page ID],
    [Slot ID]
FROM fn_dblog(NULL, NULL)
WHERE [AllocUnitName] = 'dbo.Customers'
  AND [Operation] IN (
      'LOP_INSERT_ROWS',
      'LOP_DELETE_ROWS',
      'LOP_MODIFY_ROW',
      'LOP_MODIFY_COLUMNS'
  )
ORDER BY [Current LSN];
GO

-- Show transaction timestamps
PRINT '';
PRINT 'Transaction timestamps:';

SELECT DISTINCT
    t.[Transaction ID],
    t.[Begin Time],
    t.[Transaction Name],
    d.[Operation],
    d.[AllocUnitName]
FROM fn_dblog(NULL, NULL) t
JOIN fn_dblog(NULL, NULL) d ON t.[Transaction ID] = d.[Transaction ID]
WHERE t.[Operation] = 'LOP_BEGIN_XACT'
  AND d.[AllocUnitName] = 'dbo.Customers'
  AND d.[Operation] IN (
      'LOP_INSERT_ROWS',
      'LOP_DELETE_ROWS',
      'LOP_MODIFY_ROW',
      'LOP_MODIFY_COLUMNS'
  )
ORDER BY t.[Begin Time];
GO

-- Summary
PRINT '';
PRINT 'Summary:';
SELECT
    [Operation],
    COUNT(*) AS RecordCount
FROM fn_dblog(NULL, NULL)
WHERE [AllocUnitName] = 'dbo.Customers'
  AND [Operation] IN (
      'LOP_INSERT_ROWS',
      'LOP_DELETE_ROWS',
      'LOP_MODIFY_ROW',
      'LOP_MODIFY_COLUMNS'
  )
GROUP BY [Operation]
ORDER BY [Operation];
GO
