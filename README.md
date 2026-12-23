# Hotel Reservation System a demo project to create a Room, Book a room, and configure payment

## Start

The apps run in Docker and use the shared SQL Server, Keycloak and Mailpit of the `Infrastructure` repository,
expected next to this one. This setup is for a developer machine only; do not deploy it.

You need Docker Desktop and PowerShell 7.

```powershell
./start.ps1
```

The first run asks for the shared SQL Server password and the Keycloak admin password (both are documented in the
Infrastructure repository) and stores them in the git-ignored `.env`. The script starts the Docker engine if it is
stopped, starts the `mssql`, `keycloak` and `mail` services without recreating running ones, applies the Keycloak
realm `hms`, builds the images, prepares the database and starts the apps. It is safe to run again.

| Part | Address |
|---|---|
| Guest site | http://localhost:5103 |
| Admin site | http://localhost:5102 |
| API | http://localhost:5101 (`/health/live`, `/health/ready`) |
| Mail inbox | http://localhost:8025 |

| Option | Use |
|---|---|
| `-InfrastructurePath <folder>` | Infrastructure repository elsewhere (or set `HMS_INFRASTRUCTURE_PATH`) |
| `-BackupConfirmed` | Upgrade a database that holds data, after you backed it up |
| `-ImportImages <folder>` | Copy the room images of an old installation into the images volume |

Room photos of an upgraded installation: `-ImportImages` copies the files, but the sites show them again only after
the catalogue upgrade (delivery slice 3), because the old database stores the old site's full address.

Settings are described in `.env.example`; sign-in providers in `config/auth.env.example`.
Logs: `docker compose logs hms-api hms-admin hms-guest`. Stop the apps with `docker compose down`; the volumes
`hms-images`, `hms-keys` and `hms-reports` and the database stay.

To replace a deployed version with the previous one, check out the previous commit and run `./start.ps1` again. If the
database was upgraded in between, restore the backup first.

## Sign-in

People sign in through Keycloak (realm `hms`). The demo accounts are `demo-admin` (role `Admin`) and `demo-user`
(role `User`); `start.ps1` generates their passwords into `.env`. New guests register themselves. Give someone a staff
role in the Keycloak admin console under Users, Role mapping. Verification and reset mails arrive in the local inbox.

Google sign-in appears on the Keycloak page once `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` are set in `.env` and
`start.ps1` (or `scripts/Set-KeycloakRealm.ps1`) has run again. Setup steps, and how to add or remove other providers:
[docs/add-a-provider.md](docs/add-a-provider.md).

## Backup and restore

`start.ps1` stops with exit code 2, changing nothing, when a database with data must be upgraded. Back it up, then
run `./start.ps1 -BackupConfirmed`. The commands below use the default database name; `sqlcmd` asks for the
password.

Backup (use a new file name each time, for example with the date and time):

```powershell
docker exec -it local-sql-server-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "BACKUP DATABASE [HotelManagementSystem] TO DISK = N'HotelManagementSystem_<timestamp>.bak' WITH COPY_ONLY, CHECKSUM"
```

Restore. Stop the apps first (`docker compose stop`):

```powershell
docker exec -it local-sql-server-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d master -Q "ALTER DATABASE [HotelManagementSystem] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [HotelManagementSystem] FROM DISK = N'HotelManagementSystem_<timestamp>.bak' WITH REPLACE, CHECKSUM; ALTER DATABASE [HotelManagementSystem] SET MULTI_USER;"
```

The backup file is kept in the shared SQL Server's backup folder inside its volume. Room images are not part of it.

## Tests

```powershell
dotnet test --solution HotelManagementSystem.slnx
```

Tests that need SQL Server are skipped unless `HMS_TEST_SQL` holds a server connection string without a database.

Browser tests run against the started application: `./scripts/Test-EndToEnd.ps1 -InstallBrowsers` the first time,
then `./scripts/Test-EndToEnd.ps1`.
