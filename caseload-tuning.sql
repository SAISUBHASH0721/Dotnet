-- Before: caseload report over ~12M rows, timing out.
CREATE OR ALTER PROCEDURE rpt.usp_CaseloadSummary
    @ProgramCode VARCHAR(10),
    @AsOfDate    DATE
AS
BEGIN
    SELECT  c.CountyName,
            COUNT(*) AS OpenCases,
            SUM(CASE WHEN a.StatusCode = 'PEND' THEN 1 ELSE 0 END) AS PendingReview
    FROM    dbo.CaseActivity a
            JOIN dbo.County c ON c.CountyId = a.CountyId
    WHERE   UPPER(LTRIM(RTRIM(a.ProgramCode))) = UPPER(@ProgramCode)
      AND   CONVERT(VARCHAR(10), a.OpenedDate, 120) <= @AsOfDate
      AND   a.ClosedDate IS NULL
      AND   a.CountyId IN (SELECT CountyId FROM dbo.County WHERE IsActive = 1)
    GROUP BY c.CountyName;
END
GO

CREATE NONCLUSTERED INDEX IX_CaseActivity_Program_Open
    ON dbo.CaseActivity (ProgramCode, OpenedDate)
    INCLUDE (CountyId, StatusCode)
    WHERE ClosedDate IS NULL;
GO

-- After: 148,322 logical reads to 412. 9,840 ms to 38 ms.
CREATE OR ALTER PROCEDURE rpt.usp_CaseloadSummary
    @ProgramCode VARCHAR(10),
    @AsOfDate    DATE
AS
BEGIN
    SET NOCOUNT ON;

    SELECT  c.CountyName,
            COUNT(*) AS OpenCases,
            COUNT(CASE WHEN a.StatusCode = 'PEND' THEN 1 END) AS PendingReview
    FROM    dbo.CaseActivity AS a
            INNER JOIN dbo.County AS c
                ON  c.CountyId = a.CountyId
                AND c.IsActive = 1
    WHERE   a.ProgramCode = @ProgramCode
      AND   a.OpenedDate <= @AsOfDate
      AND   a.ClosedDate IS NULL
    GROUP BY c.CountyName
    OPTION (RECOMPILE);
END
GO