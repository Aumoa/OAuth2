using SQLMigration;

namespace OAuth2.SQL;

internal sealed class AddOfflineConsentVersion : IScript
{
    public string Name => "Add_offline_consent_version";

    public int InstalledRank => 24;

    public string UpSql => """
        ALTER TABLE `oauth_grant`
            ADD COLUMN `consent_version` CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NULL,
            ADD COLUMN `legacy_refresh_revoked` BOOLEAN NOT NULL DEFAULT FALSE;
        ALTER TABLE `oauth_refresh_token`
            ADD COLUMN `consent_version` CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NULL;
        """;

    public string DownSql => """
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Offline consent revocation requires a forward migration';
        """;
}
