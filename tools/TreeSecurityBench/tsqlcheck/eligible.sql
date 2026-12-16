-- Berechtigte Mandanten: GetEligibleTenantsForTenantUsers (von den Mitgliedschaften nach UNTEN) gegen
-- GetUpwardsRoleTreeForLabels(@labels, NULL) (der bisherige Weg, Rekursion ueber ALLE Rollen).
-- Laeuft nach objects.sql auf treecheck (Gleichheit) und auf loadcheck (Gleichheit + Kosten).
-- Erwartet: OLD_ONLY = 0 und NEW_ONLY = 0 fuer jeden Benutzer.
SET NOCOUNT ON;

IF OBJECT_ID('tempdb..#old') IS NOT NULL DROP TABLE #old;
IF OBJECT_ID('tempdb..#new') IS NOT NULL DROP TABLE #new;

DECLARE @t datetime2 = SYSDATETIME();
SELECT DISTINCT u.Id AS UserId, tu.TenantId AS MemberTenantId, f.OutermostLeafTenantId AS LeafTenantId
INTO #old
FROM dbo.Users u
CROSS APPLY dbo.GetUpwardsRoleTreeForLabels(N'["' + STRING_ESCAPE(u.NormalizedUserName, 'json') + N'"]', NULL) f
INNER JOIN dbo.TenantUsers tu ON tu.TenantUserId = f.TenantUserId;
DECLARE @oldMs int = DATEDIFF(ms, @t, SYSDATETIME());

SET @t = SYSDATETIME();
SELECT DISTINCT u.Id AS UserId, e.MemberTenantId, e.LeafTenantId
INTO #new
FROM dbo.Users u
CROSS APPLY dbo.GetEligibleTenantsForTenantUsers(
    (SELECT N'[' + STRING_AGG(CAST(tu.TenantUserId AS nvarchar(20)), N',') + N']'
     FROM dbo.TenantUsers tu WHERE tu.UserId = u.Id)) e;
DECLARE @newMs int = DATEDIFF(ms, @t, SYSDATETIME());

SELECT 'EL|' + u.Id
       + '|' + CAST((SELECT COUNT(*) FROM #old o WHERE o.UserId = u.Id) AS varchar(20))
       + '|' + CAST((SELECT COUNT(*) FROM #new n WHERE n.UserId = u.Id) AS varchar(20))
       + '|OLD_ONLY=' + CAST((SELECT COUNT(*) FROM (SELECT * FROM #old WHERE UserId = u.Id EXCEPT SELECT * FROM #new WHERE UserId = u.Id) x) AS varchar(20))
       + '|NEW_ONLY=' + CAST((SELECT COUNT(*) FROM (SELECT * FROM #new WHERE UserId = u.Id EXCEPT SELECT * FROM #old WHERE UserId = u.Id) x) AS varchar(20))
FROM dbo.Users u
ORDER BY u.Id;

SELECT 'DIFF|old|' + CAST(UserId AS varchar(100)) + '|' + CAST(MemberTenantId AS varchar(20)) + '|' + CAST(LeafTenantId AS varchar(20))
FROM (SELECT * FROM #old EXCEPT SELECT * FROM #new) x
UNION ALL
SELECT 'DIFF|new|' + CAST(UserId AS varchar(100)) + '|' + CAST(MemberTenantId AS varchar(20)) + '|' + CAST(LeafTenantId AS varchar(20))
FROM (SELECT * FROM #new EXCEPT SELECT * FROM #old) y;

SELECT 'MS|old=' + CAST(@oldMs AS varchar(20)) + '|new=' + CAST(@newMs AS varchar(20));
