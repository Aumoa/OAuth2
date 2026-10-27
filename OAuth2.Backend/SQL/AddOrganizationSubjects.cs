using SQLMigration;

namespace OAuth2.SQL;

internal sealed class AddOrganizationSubjects : IScript
{
    public string Name => "Add_organization_subjects_and_namespaced_clients";

    public int InstalledRank => 23;

    public string UpSql => """
        ALTER TABLE `organization` ADD COLUMN `sub` VARCHAR(128) NULL AFTER `id`;
        UPDATE `organization` SET `sub` = LOWER(HEX(RANDOM_BYTES(16)));
        ALTER TABLE `organization`
            MODIFY COLUMN `sub` VARCHAR(128) NOT NULL,
            ADD UNIQUE INDEX `UNQ__organization__sub` (`sub`);

        UPDATE `client` c
        INNER JOIN `organization` o
            ON c.`owner_id` = CONCAT('organization:', LOWER(SHA2(o.`id`, 256)))
        SET c.`owner_id` = CONCAT('organization:', LOWER(SHA2(o.`sub`, 256)));

        ALTER TABLE `client_role_assignment` DROP FOREIGN KEY `FK__client_role_assignment__role`;
        ALTER TABLE `client_role` DROP FOREIGN KEY `FK__client_role__client`;
        ALTER TABLE `client` MODIFY COLUMN `id` VARCHAR(320) NOT NULL;
        ALTER TABLE `client_claim` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `client_secret` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `oauth_grant` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `oauth_refresh_token` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `client_api_key`
            MODIFY COLUMN `client_id` VARCHAR(320) NULL DEFAULT NULL,
            MODIFY COLUMN `allowed_client_id` VARCHAR(320) NULL;
        ALTER TABLE `client_role` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `client_role_assignment` MODIFY COLUMN `client_id` VARCHAR(320) NOT NULL;
        ALTER TABLE `client_role` ADD CONSTRAINT `FK__client_role__client`
            FOREIGN KEY (`client_id`) REFERENCES `client` (`id`) ON DELETE CASCADE;
        ALTER TABLE `client_role_assignment` ADD CONSTRAINT `FK__client_role_assignment__role`
            FOREIGN KEY (`client_id`, `role_id`) REFERENCES `client_role` (`client_id`, `id`) ON DELETE CASCADE;

        ALTER TABLE `client` ADD COLUMN `application_id` VARCHAR(128) NULL AFTER `owner_id`;
        UPDATE `client` SET `application_id` = `id`;
        ALTER TABLE `client`
            MODIFY COLUMN `application_id` VARCHAR(128) NOT NULL,
            ADD UNIQUE INDEX `UNQ__client__owner_application_id` (`owner_id`, `application_id`);
        """;

    // Issued client identifiers and organization generations cannot safely be rolled back.
    public string DownSql => """
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Organization subjects and issued client IDs require a forward migration';
        """;
}
