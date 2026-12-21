namespace ECafe.Infrastructure.Migrations;

/// <summary>Ilk public kecidi hemin DB transaction-inda tutur; migration ve real PG testleri eyni SQL-i isledir.</summary>
public static class RestaurantDiscovery104Sql
{
    public const string InstallSql = """
        CREATE FUNCTION notification.capture_restaurant_discovery() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE rid integer;
        BEGIN
          IF TG_TABLE_NAME = 'restaurants' THEN rid := NEW.id; ELSE rid := NEW.restaurant_id; END IF;
          -- Serialize eligibility changes without upgrading the foreign key's compatible KEY SHARE locks.
          PERFORM id FROM core.restaurants WHERE id = rid FOR NO KEY UPDATE;
          INSERT INTO notification.restaurant_discoveries
            ("RestaurantId", "RestaurantName", "PublishedAt", "AudienceMaxUserId", "CursorUserId", "CompletedAt")
          SELECT r.id, r.name, clock_timestamp(), COALESCE((SELECT MAX(id) FROM auth.users), 0), 0, NULL
          FROM core.restaurants r WHERE r.id = rid AND r.is_active AND NOT r."IsDeleted"
            AND EXISTS (SELECT 1 FROM core.restaurant_contracts c WHERE c.restaurant_id = rid
              AND c.status_id = 6003 AND NOT c."IsDeleted")
          ON CONFLICT ("RestaurantId") DO NOTHING;
          RETURN NEW;
        END $$;
        CREATE TRIGGER restaurant_discovery_on_restaurant
          AFTER INSERT OR UPDATE OF is_active, "IsDeleted" ON core.restaurants
          FOR EACH ROW EXECUTE FUNCTION notification.capture_restaurant_discovery();
        CREATE TRIGGER restaurant_discovery_on_contract
          AFTER INSERT OR UPDATE OF status_id, "IsDeleted", restaurant_id ON core.restaurant_contracts
          FOR EACH ROW EXECUTE FUNCTION notification.capture_restaurant_discovery();
        """;

    // Migration baslangicinda artiq public olan restoranlara geriye donuk yayim edilmir.
    public const string BaselineSql = """
        INSERT INTO notification.restaurant_discoveries
          ("RestaurantId", "RestaurantName", "PublishedAt", "AudienceMaxUserId", "CursorUserId", "CompletedAt")
        SELECT r.id, r.name, clock_timestamp(), 0, 0, clock_timestamp()
        FROM core.restaurants r WHERE r.is_active AND NOT r."IsDeleted" AND EXISTS (
          SELECT 1 FROM core.restaurant_contracts c WHERE c.restaurant_id = r.id AND c.status_id = 6003 AND NOT c."IsDeleted")
        ON CONFLICT ("RestaurantId") DO NOTHING;
        """;

    public const string RemoveSql = """
        DROP TRIGGER IF EXISTS restaurant_discovery_on_contract ON core.restaurant_contracts;
        DROP TRIGGER IF EXISTS restaurant_discovery_on_restaurant ON core.restaurants;
        DROP FUNCTION IF EXISTS notification.capture_restaurant_discovery();
        """;
}
