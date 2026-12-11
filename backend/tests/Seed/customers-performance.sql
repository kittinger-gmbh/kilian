/*
 * Performance seed for the customers (feature 015, T122, quickstart SC-007 / SC-001 / SC-008 checks).
 *
 * Fills a fresh, migrated Kilian database with: 3 discount levels (one default), 10.000 customers with first and last name,
 * street, house number, PLZ, Ort, e-mail, phone, a discount level (every fourth without one), a card number from the customer
 * range (prefix 2147391, five scrambled digits, GS1 check digit) with its row in CustomerCardNumbers, 2 % deactivated, and
 * every tenth customer with a last sale date (LastSaleAt, the retention sweep reads it). The sales themselves are not seeded:
 * no RegisterTransactions link to these customers, so the revenue figures of a customer read 0 on this database.
 *
 * Run inside the SQL Server network, against an empty database that the application has already migrated (the first start of
 * the app creates the schema), for example:
 *   sqlcmd -S kilian-sql -U sa -d kilian_perf -C -i customers-performance.sql    (password from SQLCMDPASSWORD, never in the file)
 * The script refuses to run when customers or discount levels already exist. Set-based T-SQL only: no loop over customers.
 *
 * Deterministic apart from the ids (NEWID) and the timestamps (now): the card body is (n * 7919) mod 100000, a bijection on
 * 0..99999, so no two seeded customers share a number. The application's own generator (CustomerCardCounter, scrambled the same
 * way in the code) is not advanced by this seed; it never issues a number that is already in CustomerCardNumbers.
 */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;

IF EXISTS (SELECT 1 FROM dbo.Customers) OR EXISTS (SELECT 1 FROM dbo.DiscountLevels)
    THROW 50000, N'customers-performance.sql: the database already holds customers or discount levels; seed a fresh database only.', 1;

DECLARE @CustomerCount int = 10000;
DECLARE @Now datetimeoffset = SYSDATETIMEOFFSET();

BEGIN TRANSACTION;

-- Discount levels: names unique (case-insensitive), at most one default.
DECLARE @Stammkunde uniqueidentifier = NEWID();
DECLARE @Gold uniqueidentifier = NEWID();
DECLARE @Silber uniqueidentifier = NEWID();

INSERT INTO dbo.DiscountLevels (Id, Name, [Percent], IsDefault)
VALUES (@Stammkunde, N'Stammkunde', 10.00, 1),
       (@Gold, N'Gold', 15.00, 0),
       (@Silber, N'Silber', 5.00, 0);

-- The customers with their ids, numbers and card numbers, built once and inserted from here.
CREATE TABLE #Customers (
    n int NOT NULL PRIMARY KEY,
    Id uniqueidentifier NOT NULL,
    Number int NOT NULL,
    FirstName nvarchar(100) NOT NULL,
    LastName nvarchar(100) NOT NULL,
    Street nvarchar(150) NOT NULL,
    HouseNumber nvarchar(30) NOT NULL,
    Plz char(4) NOT NULL,
    Place nvarchar(100) NOT NULL,
    Email nvarchar(254) NOT NULL,
    Phone nvarchar(40) NOT NULL,
    DiscountLevelId uniqueidentifier NULL,
    CardEan char(13) NOT NULL,
    Status tinyint NOT NULL,
    CreatedAt datetimeoffset NOT NULL,
    LastSaleAt datetimeoffset NULL
);

-- Numbers 1..10.000 from a tally over sys.all_objects (no loop).
;WITH N AS (
    SELECT TOP (@CustomerCount) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
),
Body AS (
    SELECT n, RIGHT(CONCAT(N'00000', CAST((n * 7919) % 100000 AS varchar(5))), 5) AS body
    FROM N
),
Prefix AS (
    SELECT n, CONCAT(N'2147391', body) AS p12 FROM Body
),
Digits AS (
    SELECT n, p12,
           CAST(SUBSTRING(p12, 1, 1) AS int) AS d1,  CAST(SUBSTRING(p12, 2, 1) AS int) AS d2,
           CAST(SUBSTRING(p12, 3, 1) AS int) AS d3,  CAST(SUBSTRING(p12, 4, 1) AS int) AS d4,
           CAST(SUBSTRING(p12, 5, 1) AS int) AS d5,  CAST(SUBSTRING(p12, 6, 1) AS int) AS d6,
           CAST(SUBSTRING(p12, 7, 1) AS int) AS d7,  CAST(SUBSTRING(p12, 8, 1) AS int) AS d8,
           CAST(SUBSTRING(p12, 9, 1) AS int) AS d9,  CAST(SUBSTRING(p12, 10, 1) AS int) AS d10,
           CAST(SUBSTRING(p12, 11, 1) AS int) AS d11, CAST(SUBSTRING(p12, 12, 1) AS int) AS d12
    FROM Prefix
),
Card AS (
    -- GS1 check digit of the 12 digits: weights 1 and 3 alternating from the left.
    SELECT n, p12,
           CONCAT(p12, CAST((10 - ((d1 + d3 + d5 + d7 + d9 + d11) + 3 * (d2 + d4 + d6 + d8 + d10 + d12)) % 10) % 10 AS char(1))) AS ean
    FROM Digits
)
INSERT INTO #Customers (n, Id, Number, FirstName, LastName, Street, HouseNumber, Plz, Place, Email, Phone,
                        DiscountLevelId, CardEan, Status, CreatedAt, LastSaleAt)
SELECT c.n,
       NEWID(),
       NEXT VALUE FOR dbo.CustomerNumbers,
       CHOOSE(c.n % 12 + 1, N'Anna', N'Ben', N'Clara', N'David', N'Eva', N'Felix', N'Greta', N'Hannes', N'Ines', N'Jonas', N'Lena', N'Maximilian'),
       CHOOSE(c.n % 15 + 1, N'Muster', N'Gruber', N'Huber', N'Bauer', N'Wagner', N'Mayer', N'Pichler', N'Steiner', N'Moser', N'Berger',
                            N'Fuchs', N'Kaiser', N'Lechner', N'Hofer', N'Winkler'),
       CHOOSE(c.n % 8 + 1, N'Hauptstraße', N'Dorfgasse', N'Bahnhofstraße', N'Gartenweg', N'Seestraße', N'Schulgasse', N'Marktplatz', N'Bergweg'),
       CAST(c.n % 120 + 1 AS nvarchar(30)),
       CAST(1000 + (c.n * 37) % 9000 AS char(4)),
       CHOOSE(c.n % 6 + 1, N'Wien', N'Innsbruck', N'Graz', N'Linz', N'Salzburg', N'Klagenfurt'),
       CONCAT(N'kunde', c.n, N'@example.test'),
       CONCAT(N'+43 660 ', RIGHT(CONCAT(N'0000000', CAST(c.n AS varchar(7))), 7)),
       CASE c.n % 4 WHEN 0 THEN NULL WHEN 1 THEN @Silber WHEN 2 THEN @Stammkunde ELSE @Gold END,
       card.ean,
       CASE WHEN c.n % 50 = 0 THEN 2 ELSE 1 END,
       DATEADD(DAY, -(c.n % 1500), @Now),
       CASE WHEN c.n % 10 = 0 THEN DATEADD(DAY, -(c.n % 300), @Now) ELSE NULL END
FROM N AS c
JOIN Card AS card ON card.n = c.n;

INSERT INTO dbo.Customers (Id, Number, Status, FirstName, LastName, Street, HouseNumber, Plz, Place, Email, Phone,
                           DiscountLevelId, CardEan, CreatedAt, LastSaleAt)
SELECT Id, Number, Status, FirstName, LastName, Street, HouseNumber, Plz, Place, Email, Phone,
       DiscountLevelId, CardEan, CreatedAt, LastSaleAt
FROM #Customers;

-- Every card number is recorded (research R7): Origin 1 = generated, CustomerId is the holder.
INSERT INTO dbo.CustomerCardNumbers (Ean, CustomerId, Origin, IssuedAt)
SELECT CardEan, Id, 1, @Now
FROM #Customers;

DROP TABLE #Customers;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM dbo.Customers) AS Customers,
    (SELECT COUNT(*) FROM dbo.Customers WHERE Status = 2) AS Deactivated,
    (SELECT COUNT(*) FROM dbo.Customers WHERE DiscountLevelId IS NULL) AS WithoutLevel,
    (SELECT COUNT(*) FROM dbo.Customers WHERE LastSaleAt IS NOT NULL) AS WithLastSale,
    (SELECT COUNT(*) FROM dbo.CustomerCardNumbers) AS CardNumbers;
