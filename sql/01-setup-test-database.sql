/*
    SQL Row Recover — Test Environment Setup

    Creates a test database and table, inserts sample data,
    then performs DML operations (UPDATE, DELETE, INSERT)
    so there are log records to recover from.

    Run this on your test SQL Server instance before using
    the SqlRowRecover CLI tool.
*/

-- Create test database with FULL recovery model
-- (required to retain log records for point-in-time recovery)
IF DB_ID('SqlRowRecoverTest') IS NOT NULL
    DROP DATABASE SqlRowRecoverTest;
GO

CREATE DATABASE SqlRowRecoverTest;
GO

ALTER DATABASE SqlRowRecoverTest SET RECOVERY FULL;
GO

USE SqlRowRecoverTest;
GO

-- Take an initial full backup so log records are retained
-- (without a backup, SQL Server won't retain log records even in FULL recovery)
BACKUP DATABASE SqlRowRecoverTest
TO DISK = 'NUL'; -- Discard the backup; we just need the LSN chain started
GO

-- Create a realistic test table
CREATE TABLE dbo.Customers (
    CustomerID   INT IDENTITY(1,1) PRIMARY KEY,
    FirstName    NVARCHAR(50)   NOT NULL,
    LastName     NVARCHAR(50)   NOT NULL,
    Email        VARCHAR(100)   NULL,
    Balance      DECIMAL(10,2)  NOT NULL DEFAULT 0,
    IsActive     BIT            NOT NULL DEFAULT 1,
    CreatedDate  DATETIME       NOT NULL DEFAULT GETDATE(),
    Notes        NVARCHAR(500)  NULL
);
GO

-- Insert sample data
INSERT INTO dbo.Customers (FirstName, LastName, Email, Balance, IsActive, Notes)
VALUES
    (N'Alice',   N'Johnson',  'alice@example.com',    1500.00, 1, N'VIP customer'),
    (N'Bob',     N'Smith',    'bob@example.com',       250.75, 1, N'New customer'),
    (N'Charlie', N'Williams', 'charlie@example.com',  3200.50, 1, NULL),
    (N'Diana',   N'Brown',    'diana@example.com',      0.00, 0, N'Account suspended'),
    (N'Eve',     N'Davis',    'eve@example.com',       875.00, 1, N'Preferred'),
    (N'Frank',   N'Miller',   'frank@example.com',    4100.00, 1, N'Enterprise account'),
    (N'Grace',   N'Wilson',   'grace@example.com',     125.25, 1, NULL),
    (N'Hank',    N'Moore',    'hank@example.com',     2000.00, 1, N'Monthly subscriber'),
    (N'Ivy',     N'Taylor',   'ivy@example.com',       50.00, 0, N'Trial expired'),
    (N'Jack',    N'Anderson', 'jack@example.com',      999.99, 1, N'Referral bonus applied');
GO

PRINT 'Initial data loaded. Current state:';
SELECT * FROM dbo.Customers;
GO

-- ============================================================
-- Now simulate the "oops" moments that need recovery
-- ============================================================

-- Wait a moment so timestamps are distinguishable
WAITFOR DELAY '00:00:02';

-- Oops #1: Accidentally update ALL balances instead of one
-- (forgot the WHERE clause)
PRINT '';
PRINT '>>> Simulating bad UPDATE (no WHERE clause)...';
UPDATE dbo.Customers SET Balance = 0;
GO

-- Oops #2: Delete a customer by mistake
PRINT '>>> Simulating accidental DELETE...';
DELETE FROM dbo.Customers WHERE CustomerID = 3; -- Charlie Williams
GO

-- Oops #3: Another bad update — wrong email domain
PRINT '>>> Simulating wrong UPDATE...';
UPDATE dbo.Customers SET Email = 'wrong@bad-domain.com' WHERE CustomerID = 1;
GO

-- Oops #4: Bulk delete (really bad day)
PRINT '>>> Simulating bulk DELETE...';
DELETE FROM dbo.Customers WHERE CustomerID IN (7, 8, 9);
GO

PRINT '';
PRINT 'Post-disaster state:';
SELECT * FROM dbo.Customers;
GO

PRINT '';
PRINT '════════════════════════════════════════════════════════════';
PRINT ' Test database ready. Run SqlRowRecover against it:';
PRINT '';
PRINT '   SqlRowRecover -s localhost -d SqlRowRecoverTest -t dbo.Customers';
PRINT '';
PRINT ' To see only deletes:';
PRINT '   SqlRowRecover -s localhost -d SqlRowRecoverTest -t dbo.Customers -o Delete';
PRINT '════════════════════════════════════════════════════════════';
GO
