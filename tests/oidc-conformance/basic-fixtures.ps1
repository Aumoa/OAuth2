# Sourced by run.ps1 after the disposable MySQL instance has migrated.
$account = 'oidf-local'
$password = 'OidfLocalTestOnly42'
$salt = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
$hash = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
    $password, $salt, 100000, [Security.Cryptography.HashAlgorithmName]::SHA256, 32)
$passwordHash = '{0}${1}${2}' -f [Convert]::ToBase64String($hash), [Convert]::ToBase64String($salt), 100000
$config.alias = 'oauth2-local-basic'
$callback = "https://nginx:8443/test/a/$($config.alias)/callback"
$statements = @"
START TRANSACTION;
INSERT IGNORE INTO account (id, password, sub, name, email)
VALUES ('$account', '$passwordHash', 'oidf-local-subject', 'OIDF Local User', 'oidf-local@example.test');
DELETE FROM account_claim WHERE account_id = '$account';
INSERT INTO account_claim (account_id, name, value)
VALUES ('$account', 'given_name', 'Local'), ('$account', 'family_name', 'User'),
       ('$account', 'middle_name', 'OIDF'), ('$account', 'nickname', 'LocalUser'),
       ('$account', 'profile', 'https://example.test/profile'),
       ('$account', 'picture', 'https://example.test/picture.png'),
       ('$account', 'website', 'https://example.test/'),
       ('$account', 'gender', 'unspecified'), ('$account', 'birthdate', '1990-01-01'),
       ('$account', 'zoneinfo', 'Etc/UTC'), ('$account', 'locale', 'en'),
       ('$account', 'address', '{"country":"US","locality":"Example City"}'),
       ('$account', 'phone_number', '+12025550123'), ('$account', 'phone_number_verified', 'true');
"@

foreach ($slot in 'client', 'client2', 'client_secret_post') {
    $id = "oidf-local-$slot"
    $secret = "o2s_local_only_${slot}_test_secret"
    $prefix = $secret.Substring(0, 12)
    $config[$slot] = @{ client_id = $id; client_secret = $secret }
    $statements += @"

INSERT IGNORE INTO client (id, owner_id, application_id, name, application_type, requires_secret)
VALUES ('$id', '$account', '$slot', '$id', 'web', TRUE);
DELETE FROM client_claim WHERE client_id = '$id' AND name IN ('scope', 'redirect_uri');
INSERT INTO client_claim (client_id, name, value)
VALUES ('$id', 'redirect_uri', '$callback'), ('$id', 'scope', 'openid'),
       ('$id', 'scope', 'profile'), ('$id', 'scope', 'email'), ('$id', 'scope', 'address'),
       ('$id', 'scope', 'phone'), ('$id', 'scope', 'offline_access');
INSERT INTO client_secret (client_id, secret_prefix, secret_hash, created_at)
SELECT '$id', '$prefix', UNHEX(SHA2('$secret', 256)), UTC_TIMESTAMP()
WHERE NOT EXISTS (SELECT 1 FROM client_secret WHERE client_id = '$id' AND secret_hash = UNHEX(SHA2('$secret', 256)));
"@
}
$statements += "`nCOMMIT;"
$statements | docker compose -f $compose exec -T -e MYSQL_PWD=oidc-local-db mysql mysql -uoidc_test oidc_conformance

$env:OIDC_TEST_ACCOUNT = $account
$env:OIDC_TEST_PASSWORD = $password
