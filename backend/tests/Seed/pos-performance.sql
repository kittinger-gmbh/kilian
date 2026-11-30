/*
 * Performance seed for the point of sale (feature 010, T134, quickstart R15a).
 *
 * Fills a fresh, migrated Kilian database with: 5.000 articles (with EANs), 2 registers on one sales location with their
 * states, 365 closed business days (today's day is not created, so the first sale of today opens it), 150 cash sales per day
 * (75 per register, ~54.750 transactions), ~164.000 sale lines, the tax totals per transaction and rate, the finalized
 * "Verkauf" stock movements with their ledger rows, one delivery with the initial stock, and one closing per register and day.
 * Every state row agrees with the journal: balance = turnover = sum of the sales, last number = number of the latest sale,
 * closing figures = the day's rows, stock = delivery minus sold quantities.
 *
 * Run inside the SQL Server network, against an empty database that the application has already migrated (the first start of
 * the app creates the schema), for example:
 *   sqlcmd -S kilian-sql -U sa -d kilian_perf -C -i pos-performance.sql    (password from SQLCMDPASSWORD, never in the file)
 * The script refuses to run when articles or registers already exist. Set-based T-SQL only: no loop over transactions.
 *
 * Amounts: prices 1,00 to 81,60, counts 1 or 2, no discounts, cash only. Deterministic: the same data on every run.
 * Shop time is approximated with a fixed +01:00 offset (the perf data needs realistic dates, not a DST-exact clock).
 */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;

IF EXISTS (SELECT 1 FROM dbo.Articles) OR EXISTS (SELECT 1 FROM dbo.Registers)
    THROW 50000, N'pos-performance.sql: the database already holds articles or registers; seed a fresh database only.', 1;

-- One transaction: a failure rolls the whole seed back (XACT_ABORT), so a rerun on the same database is refused, never half done.
BEGIN TRANSACTION;

DECLARE @ArticleCount int = 5000;
DECLARE @Days int = 365;
DECLARE @TransactionsPerDay int = 150;
DECLARE @PerRegisterPerDay int = @TransactionsPerDay / 2;

-- Days 0..364 are the 365 days before today; today has no day row yet.
DECLARE @Today date = CAST(DATEADD(HOUR, 1, SYSUTCDATETIME()) AS date);
DECLARE @FirstDay date = DATEADD(DAY, -@Days, @Today);

-- The test administrator (token claim oid) is the actor of every seeded row.
DECLARE @ActorId uniqueidentifier = 'aaaaaaaa-0000-0000-0000-000000000001';
DECLARE @ActorIdText nvarchar(128) = N'aaaaaaaa-0000-0000-0000-000000000001';
DECLARE @ActorName nvarchar(512) = N'Test Admin';

-- Reason ids fixed by the migrations (MovementReasons FixedKind 1 = Einkauf, 2 = Verkauf).
DECLARE @Einkauf uniqueidentifier = '00000000-0000-7000-8000-000000000001';
DECLARE @Verkauf uniqueidentifier = '00000000-0000-7000-8000-000000000002';

DECLARE @Location uniqueidentifier = NEWID();
DECLARE @Vendor uniqueidentifier = NEWID();
DECLARE @TaxHigh uniqueidentifier = NEWID();
DECLARE @TaxLow uniqueidentifier = NEWID();
DECLARE @AccHigh uniqueidentifier = NEWID();
DECLARE @AccLow uniqueidentifier = NEWID();
DECLARE @AccCash1 uniqueidentifier = NEWID();
DECLARE @AccCash2 uniqueidentifier = NEWID();
DECLARE @CatHigh uniqueidentifier = NEWID();
DECLARE @CatLow uniqueidentifier = NEWID();
DECLARE @Reg1 uniqueidentifier = NEWID();
DECLARE @Reg2 uniqueidentifier = NEWID();

-- ---------------------------------------------------------------------------------------------------------------------
-- Reference data: taxes, accounts, categories, vendor, location, registers and their states (balance 0, number 0).
-- ---------------------------------------------------------------------------------------------------------------------
INSERT dbo.TaxRates (Id, Percentage, IsActive) VALUES (@TaxHigh, 19.00, 1), (@TaxLow, 7.00, 1);

INSERT dbo.ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES
    (@AccHigh, 4000, N'Umsatzerloese 19 %', @TaxHigh, 1),
    (@AccLow, 4010, N'Umsatzerloese 7 %', @TaxLow, 1),
    (@AccCash1, 2000, N'Kasse Verkauf 1', NULL, 1),
    (@AccCash2, 2001, N'Kasse Verkauf 2', NULL, 1);

INSERT dbo.Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES
    (@CatHigh, N'Sonstiges', NULL, @AccHigh, 1),
    (@CatLow, N'Lebensmittel', NULL, @AccLow, 1);

INSERT dbo.Vendors (Id, Name, CalculationFactor, IsActive) VALUES (@Vendor, N'Demo-Lieferant', 1.00, 1);

INSERT dbo.StockLocations (Id, Name, IsActive) VALUES (@Location, N'Verkaufsflaeche', 1);

INSERT dbo.Registers (Id, Name, LocationId, AccountId, IsActive) VALUES
    (@Reg1, N'Kasse 1', @Location, @AccCash1, 1),
    (@Reg2, N'Kasse 2', @Location, @AccCash2, 1);

INSERT dbo.RegisterStates (RegisterId, Balance, LastNumber, TurnoverTotal, OpenDayId) VALUES
    (@Reg1, 0.00, 0, 0.00, NULL),
    (@Reg2, 0.00, 0, 0.00, NULL);

-- ---------------------------------------------------------------------------------------------------------------------
-- Numbers 1..60.000 (tally) for the sets below.
-- ---------------------------------------------------------------------------------------------------------------------
SELECT TOP (60000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
INTO #Tally
FROM sys.all_objects a CROSS JOIN sys.all_objects b;
CREATE CLUSTERED INDEX IX_Tally ON #Tally (N);

-- ---------------------------------------------------------------------------------------------------------------------
-- Articles (5.000) with their main EAN (EAN-13 with a valid check digit). Odd numbers: 19 %, even: 7 %.
-- ---------------------------------------------------------------------------------------------------------------------
CREATE TABLE #Article (
    N int NOT NULL PRIMARY KEY,
    Id uniqueidentifier NOT NULL,
    Name nvarchar(400) NOT NULL,
    CategoryId uniqueidentifier NOT NULL,
    AccountId uniqueidentifier NOT NULL,
    TaxRateId uniqueidentifier NOT NULL,
    TaxRate decimal(5,2) NOT NULL,
    BuyingPrice decimal(9,2) NOT NULL,
    SellingPrice decimal(9,2) NOT NULL,
    Base12 varchar(12) NOT NULL,
    Ean varchar(13) NULL);

INSERT #Article (N, Id, Name, CategoryId, AccountId, TaxRateId, TaxRate, BuyingPrice, SellingPrice, Base12)
SELECT
    t.N,
    NEWID(),
    N'Artikel ' + RIGHT('00000' + CAST(t.N AS varchar(5)), 5),
    CASE WHEN t.N % 2 = 0 THEN @CatLow ELSE @CatHigh END,
    CASE WHEN t.N % 2 = 0 THEN @AccLow ELSE @AccHigh END,
    CASE WHEN t.N % 2 = 0 THEN @TaxLow ELSE @TaxHigh END,
    CASE WHEN t.N % 2 = 0 THEN 7.00 ELSE 19.00 END,
    ROUND(1.00 + (t.N * 37 % 4900) / 100.0, 2),
    ROUND((1.00 + (t.N * 37 % 4900) / 100.0) * 1.6, 2),
    '4' + RIGHT('00000000000' + CAST(t.N AS varchar(11)), 11)
FROM #Tally t
WHERE t.N <= @ArticleCount;

-- EAN-13 check digit: weights 1 and 3 alternately over the first twelve digits.
;WITH digits AS (
    SELECT a.N, CAST(SUBSTRING(a.Base12, p.P, 1) AS int) * CASE WHEN p.P % 2 = 1 THEN 1 ELSE 3 END AS W
    FROM #Article a
    CROSS JOIN (VALUES (1), (2), (3), (4), (5), (6), (7), (8), (9), (10), (11), (12)) AS p(P)),
sums AS (
    SELECT N, SUM(W) AS S FROM digits GROUP BY N)
UPDATE a
SET Ean = a.Base12 + CAST((10 - s.S % 10) % 10 AS char(1))
FROM #Article a
JOIN sums s ON s.N = a.N;

INSERT dbo.Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive)
SELECT Id, Name, @Vendor, CategoryId, BuyingPrice, SellingPrice, 1 FROM #Article ORDER BY N;

INSERT dbo.ArticleEans (Ean, ArticleId, IsMain)
SELECT Ean, Id, 1 FROM #Article;

-- ---------------------------------------------------------------------------------------------------------------------
-- Initial stock: one finalized delivery (Einkauf) the day before the first sale day, 99 pieces of every article.
-- ---------------------------------------------------------------------------------------------------------------------
DECLARE @DeliveryId uniqueidentifier = NEWID();
DECLARE @DeliveredAt datetimeoffset(7) = TODATETIMEOFFSET(DATEADD(MINUTE, 480, CAST(DATEADD(DAY, -1, @FirstDay) AS datetime2(0))), '+01:00');

INSERT dbo.StockMovements (Id, Type, Status, ReasonId, VendorId, SourceLocationId, DestinationLocationId, RevertsMovementId,
    CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt, InventoryRunId)
VALUES (@DeliveryId, 1, 2, @Einkauf, @Vendor, NULL, NULL, NULL,
    @DeliveredAt, @ActorIdText, @ActorName, @DeliveredAt, @ActorIdText, @ActorName, @DeliveredAt, @ActorName, @DeliveredAt, NULL);

INSERT dbo.StockMovementLines (Id, MovementId, Position, ArticleId, ArticleName, LocationId, Quantity, EnteredAs, BaseStock)
SELECT NEWID(), @DeliveryId, CAST(N - 1 AS smallint), Id, Name, @Location, 99.000, 1, 0.000 FROM #Article;

INSERT dbo.StockMovementLocations (MovementId, LocationId, Position) VALUES (@DeliveryId, @Location, 0);

INSERT dbo.StockEntries (MovementId, ArticleId, LocationId, Delta, EffectiveAt)
SELECT @DeliveryId, Id, @Location, 99.000, @DeliveredAt FROM #Article;

-- ---------------------------------------------------------------------------------------------------------------------
-- Transactions: slot S = 0..54.749; day = S / 150; T = position of the transaction in its day (1..150); odd T goes to
-- register 1, even T to register 2, so each register has 75 numbers per day and its numbers are gap-free: 75 * day + (T + 1) / 2.
-- Recorded between 08:00 and 18:00 shop time.
-- ---------------------------------------------------------------------------------------------------------------------
CREATE TABLE #Tx (
    S int NOT NULL PRIMARY KEY,
    [Day] int NOT NULL,
    RegisterId uniqueidentifier NOT NULL,
    Number int NOT NULL,
    RecordedAt datetimeoffset(7) NOT NULL,
    TxId uniqueidentifier NOT NULL,
    MovId uniqueidentifier NOT NULL,
    Total decimal(9,2) NULL,
    BalanceAfter decimal(9,2) NULL,
    DayId uniqueidentifier NULL);

;WITH slots AS (
    SELECT t.N - 1 AS S, (t.N - 1) / @TransactionsPerDay AS [Day], (t.N - 1) % @TransactionsPerDay + 1 AS T
    FROM #Tally t
    WHERE t.N <= @Days * @TransactionsPerDay)
INSERT #Tx (S, [Day], RegisterId, Number, RecordedAt, TxId, MovId)
SELECT
    s.S,
    s.[Day],
    CASE WHEN s.T % 2 = 1 THEN @Reg1 ELSE @Reg2 END,
    s.[Day] * @PerRegisterPerDay + (s.T + 1) / 2,
    TODATETIMEOFFSET(DATEADD(MINUTE, 480 + s.T * 4, CAST(DATEADD(DAY, s.[Day], @FirstDay) AS datetime2(0))), '+01:00'),
    NEWID(),
    NEWID()
FROM slots s;

-- Lines: three per transaction, articles (37 * S + k * 1667) mod 5.000 are distinct within a transaction; counts 1 or 2.
CREATE TABLE #Line (
    TxS int NOT NULL,
    K smallint NOT NULL,
    ArticleN int NOT NULL,
    Count decimal(5,1) NOT NULL,
    UnitPrice decimal(9,2) NULL,
    LineTotal decimal(9,2) NULL,
    PRIMARY KEY (TxS, K));

INSERT #Line (TxS, K, ArticleN, Count)
SELECT t.S, CAST(k.K AS smallint), ((t.S * 37) % @ArticleCount + k.K * 1667) % @ArticleCount + 1, CAST(1 + (t.S + k.K) % 2 AS decimal(5,1))
FROM #Tx t
CROSS JOIN (VALUES (0), (1), (2)) AS k(K);

UPDATE l
SET UnitPrice = a.SellingPrice,
    LineTotal = ROUND(l.Count * a.SellingPrice, 2)
FROM #Line l
JOIN #Article a ON a.N = l.ArticleN;

UPDATE t
SET Total = x.Total
FROM #Tx t
JOIN (SELECT TxS, SUM(LineTotal) AS Total FROM #Line GROUP BY TxS) x ON x.TxS = t.S;

-- Running balance = running turnover (sales only): sum of the register's totals up to and including the transaction.
UPDATE t
SET BalanceAfter = y.Bal
FROM #Tx t
JOIN (
    SELECT S, SUM(Total) OVER (PARTITION BY RegisterId ORDER BY Number ROWS UNBOUNDED PRECEDING) AS Bal
    FROM #Tx) y ON y.S = t.S;

-- ---------------------------------------------------------------------------------------------------------------------
-- Business days: one per register and day (opened by its first sale, opening balance = balance before it).
-- ---------------------------------------------------------------------------------------------------------------------
CREATE TABLE #Day (
    RegisterId uniqueidentifier NOT NULL,
    [Day] int NOT NULL,
    DayId uniqueidentifier NOT NULL,
    [Date] date NOT NULL,
    OpenedAt datetimeoffset(7) NOT NULL,
    OpeningBalance decimal(9,2) NOT NULL,
    ClosingBalance decimal(9,2) NOT NULL,
    LastNumber int NOT NULL,
    SalesCount int NOT NULL,
    GrossTurnover decimal(11,2) NOT NULL,
    PRIMARY KEY (RegisterId, [Day]));

INSERT #Day (RegisterId, [Day], DayId, [Date], OpenedAt, OpeningBalance, ClosingBalance, LastNumber, SalesCount, GrossTurnover)
SELECT
    t.RegisterId,
    t.[Day],
    NEWID(),
    DATEADD(DAY, t.[Day], @FirstDay),
    MIN(t.RecordedAt),
    MIN(t.BalanceAfter - t.Total),
    MAX(t.BalanceAfter),
    MAX(t.Number),
    COUNT(*),
    SUM(t.Total)
FROM #Tx t
GROUP BY t.RegisterId, t.[Day];

UPDATE t
SET DayId = d.DayId
FROM #Tx t
JOIN #Day d ON d.RegisterId = t.RegisterId AND d.[Day] = t.[Day];

INSERT dbo.RegisterDays (Id, RegisterId, [Date], OpenedAt, OpeningBalance, Status)
SELECT DayId, RegisterId, [Date], OpenedAt, OpeningBalance, 2 FROM #Day;

-- ---------------------------------------------------------------------------------------------------------------------
-- Tax totals per transaction and rate (PosMath: tax = gross × rate / (100 + rate), half away from zero; net = gross − tax).
-- ---------------------------------------------------------------------------------------------------------------------
CREATE TABLE #TaxTx (
    TxS int NOT NULL,
    RegisterId uniqueidentifier NOT NULL,
    [Day] int NOT NULL,
    TxId uniqueidentifier NOT NULL,
    TaxRateId uniqueidentifier NOT NULL,
    TaxRate decimal(5,2) NOT NULL,
    Gross decimal(9,2) NOT NULL,
    Net decimal(9,2) NOT NULL,
    Tax decimal(9,2) NOT NULL,
    PRIMARY KEY (TxS, TaxRateId));

INSERT #TaxTx (TxS, RegisterId, [Day], TxId, TaxRateId, TaxRate, Gross, Net, Tax)
SELECT g.TxS, g.RegisterId, g.[Day], g.TxId, g.TaxRateId, g.TaxRate, g.Gross, g.Gross - g.Tax, g.Tax
FROM (
    SELECT
        l.TxS, t.RegisterId, t.[Day], t.TxId, a.TaxRateId, a.TaxRate,
        SUM(l.LineTotal) AS Gross,
        ROUND(CAST(SUM(l.LineTotal) AS decimal(38,10)) * a.TaxRate / (100 + a.TaxRate), 2) AS Tax
    FROM #Line l
    JOIN #Tx t ON t.S = l.TxS
    JOIN #Article a ON a.N = l.ArticleN
    GROUP BY l.TxS, t.RegisterId, t.[Day], t.TxId, a.TaxRateId, a.TaxRate) g;

-- ---------------------------------------------------------------------------------------------------------------------
-- Stock movements (Verkauf, finalized, ledger rows −count at the register's location), the sale lines and the journal.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT dbo.StockMovements (Id, Type, Status, ReasonId, VendorId, SourceLocationId, DestinationLocationId, RevertsMovementId,
    CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt, InventoryRunId)
SELECT t.MovId, 4, 2, @Verkauf, NULL, @Location, NULL, NULL,
    t.RecordedAt, @ActorIdText, @ActorName, t.RecordedAt, @ActorIdText, @ActorName, t.RecordedAt, @ActorName, t.RecordedAt, NULL
FROM #Tx t;

INSERT dbo.StockMovementLines (Id, MovementId, Position, ArticleId, ArticleName, LocationId, Quantity, EnteredAs, BaseStock)
SELECT NEWID(), t.MovId, l.K, a.Id, a.Name, NULL, l.Count, NULL, NULL
FROM #Line l
JOIN #Tx t ON t.S = l.TxS
JOIN #Article a ON a.N = l.ArticleN;

INSERT dbo.StockEntries (MovementId, ArticleId, LocationId, Delta, EffectiveAt)
SELECT t.MovId, a.Id, @Location, -l.Count, t.RecordedAt
FROM #Line l
JOIN #Tx t ON t.S = l.TxS
JOIN #Article a ON a.N = l.ArticleN;

INSERT dbo.RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter,
    Subtotal, DiscountKind, DiscountValue, DiscountAmount, Total, PaymentMethod, [Given], [Change], TurnoverAfter, CancelsTransactionId,
    StockMovementId, Reason)
SELECT t.TxId, t.RegisterId, t.Number, 1, t.DayId, t.RecordedAt, @ActorId, @ActorName, t.Total, t.BalanceAfter,
    t.Total, NULL, NULL, NULL, t.Total, 1, NULL, NULL, t.BalanceAfter, NULL,
    t.MovId, NULL
FROM #Tx t;

INSERT dbo.RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, Ean, [Count], UnitPrice, LineDiscount, DistributedDiscount,
    LineTotal, TaxRate, TaxRateId, AccountId)
SELECT t.TxId, l.K, a.Id, a.Name, a.Ean, l.Count, l.UnitPrice, 0.00, 0.00,
    l.LineTotal, a.TaxRate, a.TaxRateId, a.AccountId
FROM #Line l
JOIN #Tx t ON t.S = l.TxS
JOIN #Article a ON a.N = l.ArticleN;

INSERT dbo.RegisterSaleTaxTotals (TransactionId, TaxRateId, TaxRate, Gross, Net, Tax)
SELECT TxId, TaxRateId, TaxRate, Gross, Net, Tax FROM #TaxTx;

-- ---------------------------------------------------------------------------------------------------------------------
-- Closings: one per register and day, counted = expected = balance at the day's end, figures = the day's snapshot
-- (JSON in the shape of DayFiguresResponse, camelCase). Closed at 19:00 shop time.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT dbo.RegisterDayClosings (Id, DayId, RegisterId, Counted, Expected, LastNumber, Figures, ClosedAt, ClosedById, ClosedByName)
SELECT
    NEWID(),
    d.DayId,
    d.RegisterId,
    d.ClosingBalance,
    d.ClosingBalance,
    d.LastNumber,
    N'{"openingBalance":' + CAST(d.OpeningBalance AS varchar(20))
        + ',"salesCount":' + CAST(d.SalesCount AS varchar(10))
        + ',"grossTurnover":' + CAST(d.GrossTurnover AS varchar(20))
        + ',"returnsTotal":0.00,"cancellationsCount":0,"cancellationsTotal":0.00,"discountsTotal":0.00'
        + ',"taxTotals":[' + ISNULL(STUFF((
            SELECT ',{"taxRate":' + CAST(x.TaxRate AS varchar(10))
                + ',"gross":' + CAST(x.Gross AS varchar(20))
                + ',"net":' + CAST(x.Net AS varchar(20))
                + ',"tax":' + CAST(x.Tax AS varchar(20)) + '}'
            FROM (
                SELECT tt.TaxRate, SUM(tt.Gross) AS Gross, SUM(tt.Net) AS Net, SUM(tt.Tax) AS Tax
                FROM #TaxTx tt
                WHERE tt.RegisterId = d.RegisterId AND tt.[Day] = d.[Day]
                GROUP BY tt.TaxRate) x
            ORDER BY x.TaxRate
            FOR XML PATH(''), TYPE).value('.', 'varchar(max)'), 1, 1, ''), '')
        + ']'
        + ',"deposits":0.00,"withdrawals":0.00'
        + ',"expectedBalance":' + CAST(d.ClosingBalance AS varchar(20))
        + ',"lastNumber":' + CAST(d.LastNumber AS varchar(10)) + '}',
    TODATETIMEOFFSET(DATEADD(MINUTE, 1140, CAST(d.[Date] AS datetime2(0))), '+01:00'),
    @ActorId,
    @ActorName
FROM #Day d;

-- The states agree with the journal: balance = turnover = sum of sales, last number = number of the latest sale, no open day.
UPDATE s
SET Balance = r.Balance,
    TurnoverTotal = r.Balance,
    LastNumber = r.LastNumber
FROM dbo.RegisterStates s
JOIN (
    SELECT RegisterId, MAX(BalanceAfter) AS Balance, MAX(Number) AS LastNumber
    FROM #Tx
    GROUP BY RegisterId) r ON r.RegisterId = s.RegisterId;

-- ---------------------------------------------------------------------------------------------------------------------
COMMIT TRANSACTION;

-- Report: counts and the checks the performance run relies on (all of them must be 0 in the last column).
-- ---------------------------------------------------------------------------------------------------------------------
SELECT
    (SELECT COUNT(*) FROM dbo.Articles) AS Articles,
    (SELECT COUNT(*) FROM dbo.Registers) AS Registers,
    (SELECT COUNT(*) FROM dbo.RegisterDays) AS RegisterDays,
    (SELECT COUNT(*) FROM dbo.RegisterTransactions) AS Transactions,
    (SELECT COUNT(*) FROM dbo.RegisterSaleLines) AS SaleLines,
    (SELECT COUNT(*) FROM dbo.RegisterSaleTaxTotals) AS TaxTotals,
    (SELECT COUNT(*) FROM dbo.RegisterDayClosings) AS Closings,
    (SELECT COUNT(*) FROM dbo.StockMovements) AS StockMovements,
    (SELECT COUNT(*) FROM dbo.StockEntries) AS StockEntries,
    (SELECT COUNT(*) FROM dbo.RegisterStates s
        WHERE s.Balance <> (SELECT ISNULL(SUM(t.Total), 0) FROM dbo.RegisterTransactions t WHERE t.RegisterId = s.RegisterId)) AS BalanceMismatches,
    (SELECT COUNT(*) FROM dbo.RegisterTransactions t
        WHERE t.Total <> (SELECT SUM(l.LineTotal) FROM dbo.RegisterSaleLines l WHERE l.TransactionId = t.Id)) AS TotalMismatches,
    (SELECT COUNT(*) FROM dbo.RegisterSaleTaxTotals x
        WHERE x.Gross <> x.Net + x.Tax) AS TaxMismatches,
    (SELECT COUNT(*) FROM (
        SELECT a.Id FROM dbo.Articles a
        LEFT JOIN dbo.StockEntries e ON e.ArticleId = a.Id
        GROUP BY a.Id
        HAVING SUM(e.Delta) < 0) n) AS NegativeStockArticles;
