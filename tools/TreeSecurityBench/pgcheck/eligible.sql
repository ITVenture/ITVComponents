-- Berechtigte Mandanten: GetEligibleTenantsForTenantUsers (von den Mitgliedschaften nach UNTEN) gegen
-- GetUpwardsRoleTreeForLabels(labels, NULL) (der bisherige Weg). Gegenstueck zu tsqlcheck/eligible.sql,
-- gleiches Ausgabeformat. Erwartet: OLD_ONLY=0 und NEW_ONLY=0 fuer jeden Benutzer.
\pset tuples_only on
\pset format unaligned

DROP TABLE IF EXISTS el_old, el_new, el_ms;
CREATE TEMP TABLE el_ms (k text, ms integer);

DO $$
DECLARE t timestamptz;
BEGIN
    t := clock_timestamp();
    CREATE TEMP TABLE el_old AS
    SELECT DISTINCT u."Id" AS "UserId", tu."TenantId" AS "MemberTenantId", f."OutermostLeafTenantId" AS "LeafTenantId"
    FROM "Users" u
    CROSS JOIN LATERAL "GetUpwardsRoleTreeForLabels"(json_build_array(u."NormalizedUserName")::text, NULL::text) f
    INNER JOIN "TenantUsers" tu ON tu."TenantUserId" = f."TenantUserId";
    INSERT INTO el_ms VALUES ('old', (extract(epoch FROM clock_timestamp() - t) * 1000)::integer);

    t := clock_timestamp();
    CREATE TEMP TABLE el_new AS
    SELECT DISTINCT u."Id" AS "UserId", e."MemberTenantId", e."LeafTenantId"
    FROM "Users" u
    CROSS JOIN LATERAL "GetEligibleTenantsForTenantUsers"(
        (SELECT json_agg(tu."TenantUserId")::text FROM "TenantUsers" tu WHERE tu."UserId" = u."Id")) e;
    INSERT INTO el_ms VALUES ('new', (extract(epoch FROM clock_timestamp() - t) * 1000)::integer);
END $$;

SELECT 'EL|' || u."Id"
       || '|' || (SELECT count(*) FROM el_old o WHERE o."UserId" = u."Id")
       || '|' || (SELECT count(*) FROM el_new n WHERE n."UserId" = u."Id")
       || '|OLD_ONLY=' || (SELECT count(*) FROM (SELECT * FROM el_old WHERE "UserId" = u."Id" EXCEPT SELECT * FROM el_new WHERE "UserId" = u."Id") x)
       || '|NEW_ONLY=' || (SELECT count(*) FROM (SELECT * FROM el_new WHERE "UserId" = u."Id" EXCEPT SELECT * FROM el_old WHERE "UserId" = u."Id") x)
FROM "Users" u
ORDER BY u."Id";

SELECT 'DIFF|old|' || "UserId" || '|' || "MemberTenantId" || '|' || "LeafTenantId" FROM (SELECT * FROM el_old EXCEPT SELECT * FROM el_new) x
UNION ALL
SELECT 'DIFF|new|' || "UserId" || '|' || "MemberTenantId" || '|' || "LeafTenantId" FROM (SELECT * FROM el_new EXCEPT SELECT * FROM el_old) y;

SELECT 'MS|old=' || (SELECT ms FROM el_ms WHERE k = 'old') || '|new=' || (SELECT ms FROM el_ms WHERE k = 'new');
