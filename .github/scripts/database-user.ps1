# The web app's managed identity becomes a database user with read and write only, run by deploy.yml after the
# migrations and by db-move.yml on the target database. The user is made from the identity's client id
# (WITH SID ... TYPE = E), which the server does not look up in Microsoft Entra, so the server needs no directory role.
# A second run changes nothing; a user of the app's name left by an earlier app with another identity is replaced; a
# role beyond the two fails. It signs in with the Azure CLI's Entra token for the database, masked and never printed.
#
# From the environment: SQL_FQDN, the server's host name; DATABASE; APP_ID, the web app's resource id; APP_NAME.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data.SqlClient
$clientId = az rest --method get --url "https://management.azure.com$($env:APP_ID)/providers/Microsoft.ManagedIdentity/identities/default?api-version=2024-11-30" --query properties.clientId -o tsv
if ($LASTEXITCODE -ne 0) { throw "The web app's managed identity could not be read." }
$clientId = [guid]::Parse($clientId.Trim())
$token = az account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv
if ($LASTEXITCODE -ne 0 -or -not $token) { throw 'No database token from the Azure CLI.' }
Write-Output "::add-mask::$token"
$sql = @'
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @sid varbinary(16) = CONVERT(varbinary(16), @clientId);
DECLARE @existing varbinary(85) = (SELECT sid FROM sys.database_principals WHERE name = @name);
DECLARE @command nvarchar(max);
IF @existing IS NOT NULL AND @existing <> @sid
BEGIN
    SET @command = N'DROP USER ' + QUOTENAME(@name) + N';';
    EXEC (@command);
    PRINT N'Replaced the user of an earlier app with another identity.';
    SET @existing = NULL;
END;
IF @existing IS NULL
BEGIN
    SET @command = N'CREATE USER ' + QUOTENAME(@name) + N' WITH SID = ' + CONVERT(nvarchar(max), @sid, 1) + N', TYPE = E;';
    EXEC (@command);
    PRINT N'Created the app''s database user.';
END;
DECLARE @others nvarchar(max) = (
    SELECT STRING_AGG(r.name, N', ')
    FROM sys.database_role_members AS m
    JOIN sys.database_principals AS r ON r.principal_id = m.role_principal_id
    JOIN sys.database_principals AS u ON u.principal_id = m.member_principal_id
    WHERE u.name = @name AND r.name NOT IN (N'db_datareader', N'db_datawriter'));
IF @others IS NOT NULL
BEGIN
    DECLARE @message nvarchar(2048) = N'The app''s database user holds roles beyond read and write: ' + @others;
    THROW 50000, @message, 1;
END;
DECLARE @role sysname;
DECLARE roles CURSOR LOCAL FAST_FORWARD FOR
    SELECT role FROM (VALUES (N'db_datareader'), (N'db_datawriter')) AS wanted(role)
    WHERE NOT EXISTS (
        SELECT 1
        FROM sys.database_role_members AS m
        JOIN sys.database_principals AS r ON r.principal_id = m.role_principal_id
        JOIN sys.database_principals AS u ON u.principal_id = m.member_principal_id
        WHERE u.name = @name AND r.name = wanted.role);
OPEN roles;
FETCH NEXT FROM roles INTO @role;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @command = N'ALTER ROLE ' + QUOTENAME(@role) + N' ADD MEMBER ' + QUOTENAME(@name) + N';';
    EXEC (@command);
    PRINT N'Added the user to ' + @role + N'.';
    FETCH NEXT FROM roles INTO @role;
END;
CLOSE roles;
DEALLOCATE roles;
COMMIT;
'@
$connection = [System.Data.SqlClient.SqlConnection]::new("Server=tcp:$($env:SQL_FQDN),1433;Database=$($env:DATABASE);Encrypt=True;TrustServerCertificate=False;Connect Timeout=60")
$connection.AccessToken = $token
$connection.add_InfoMessage({ param($source, $info) Write-Output $info.Message })
try {
  $connection.Open()
  $command = $connection.CreateCommand()
  $command.CommandText = $sql
  [void]$command.Parameters.Add('@name', [System.Data.SqlDbType]::NVarChar, 128)
  $command.Parameters['@name'].Value = $env:APP_NAME
  [void]$command.Parameters.Add('@clientId', [System.Data.SqlDbType]::UniqueIdentifier)
  $command.Parameters['@clientId'].Value = $clientId
  [void]$command.ExecuteNonQuery()
  Write-Output "The database user $($env:APP_NAME) has db_datareader and db_datawriter only."
} finally {
  $connection.Dispose()
}
