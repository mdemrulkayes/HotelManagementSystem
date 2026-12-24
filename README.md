# Hotel Management System

Guests search and book hotel rooms and pay with Stripe. Staff manage hotels, rooms, bookings, refunds and reviews.
The parts: a guest site (Blazor WebAssembly), an admin site (Blazor Server), an API (ASP.NET Core) and a SQL Server
database. People sign in through Keycloak or another OpenID Connect provider.

This setup is for a developer machine only. Do not deploy it: it uses plain HTTP, development settings and the shared
local services.

## Contents

- [Set up from a clean computer](#set-up-from-a-clean-computer)
- [Daily use](#daily-use)
- [Keys and where each comes from](#keys-and-where-each-comes-from)
- [Payments with Stripe](#payments-with-stripe)
- [Email](#email)
- [Sign-in](#sign-in)
- [Upgrade an old database](#upgrade-an-old-database)
- [Backup and restore](#backup-and-restore)
- [Tests](#tests)
- [Troubleshooting](#troubleshooting)

## Set up from a clean computer

You need:

- Docker Desktop (Linux containers) and PowerShell 7.
- Git, and the .NET SDK named in `global.json` only if you want to run the tests outside Docker.
- A free Stripe account. Its test mode is enough: no real money moves. Create the account at https://stripe.com.

Steps:

1. Clone the `Infrastructure` repository and this one into the same parent folder, so that `../Infrastructure` exists.
   The Infrastructure repository holds the shared SQL Server, Keycloak and Mailpit. Elsewhere? Use
   `-InfrastructurePath` or set `HMS_INFRASTRUCTURE_PATH`.
2. Find the password of the shared SQL Server (the `mssql` service in the Infrastructure repository's
   `docker-compose.yml`) and the Keycloak admin password (its `README.md` and `.env.example`).
3. Have your Stripe test secret key ready (see [Keys](#keys-and-where-each-comes-from)). `start.ps1` creates `.env`
   from `.env.example` on the first run; add the key as `STRIPE_API_KEY` there at any time and run it again.
4. Run:

   ```powershell
   ./start.ps1
   ```

The first run asks for the two passwords above and stores them in the git-ignored `.env`. It then starts the Docker
engine if it is stopped, starts the `mssql`, `keycloak` and `mail` services of the Infrastructure repository without
recreating running ones, applies the Keycloak realm `hms`, builds the images, prepares the database with demo data and
starts the apps. It generates the demo passwords into `.env`. It is safe to run again.

Goal of the first run: a test booking confirmed within about 15 minutes (not counting the image downloads).

| Part | Address |
|---|---|
| Guest site | http://localhost:5103 |
| Admin site | http://localhost:5102 |
| API | http://localhost:5101 (`/health/live`, `/health/ready`) |
| Mail inbox (Mailpit) | http://localhost:8025 |
| Keycloak | http://localhost:8180 |

Make a first test booking: open the guest site, search rooms, choose one, sign in as `demo-user` (password
`HMS_DEMO_USER_PASSWORD` in `.env`), book, and pay with the Stripe test card `4242 4242 4242 4242`, any future date,
any CVC. The confirmation mail arrives in Mailpit. Sign in to the admin site as `demo-admin`
(`HMS_DEMO_ADMIN_PASSWORD`).

Without a Stripe key everything starts but checkout answers that payment is unavailable.

| Option of `start.ps1` | Use |
|---|---|
| `-InfrastructurePath <folder>` | Infrastructure repository elsewhere (or set `HMS_INFRASTRUCTURE_PATH`) |
| `-BackupConfirmed` | Upgrade a database that holds data, after you backed it up |
| `-ImportImages <folder>` | Copy the room images of an old installation into the images volume |
| `-WithStripeCli` | Also run the Stripe CLI, which forwards Stripe's test events to the API |

## Daily use

```powershell
./start.ps1                              # start or update everything; run it after pulling new code
docker compose ps                        # state and health of the apps
docker compose logs -f hms-api           # logs (also hms-admin, hms-guest); they are JSON lines
docker compose stop                      # stop the apps, keep everything
docker compose down                      # remove the app containers; volumes and database stay
```

The volumes `hms-images` (room photos), `hms-keys` (the admin site's data protection keys) and `hms-reports` (the
upgrade report) and the database stay across `down`. The shared services keep running; never remove their volumes.

After changing `.env` or `config/*.env`, run `./start.ps1` again (or `docker compose up -d`): settings are read when
a container is created.

To go back to a previous version, check out the previous commit and run `./start.ps1`. If the database was upgraded in
between, restore the backup first.

## Keys and where each comes from

All values live in the git-ignored `.env` (samples with placeholders: `.env.example`). Never commit real values.

| Setting | What | Where it comes from |
|---|---|---|
| `MSSQL_SA_PASSWORD` | Password of the shared SQL Server | The Infrastructure repository. Asked by `start.ps1` |
| `KEYCLOAK_ADMIN_PASSWORD` | Keycloak admin sign-in | The Infrastructure repository. Asked by `start.ps1` |
| `HMS_ADMIN_CLIENT_SECRET`, `HMS_DEMO_ADMIN_PASSWORD`, `HMS_DEMO_USER_PASSWORD` | Admin site's client secret, demo passwords | Generated by `start.ps1` |
| `STRIPE_API_KEY` | Stripe secret key, test mode (`sk_test_...`) | https://dashboard.stripe.com/test/apikeys, with "Test mode" on |
| `STRIPE_WEBHOOK_SECRET` | Webhook signing secret (`whsec_...`) | Printed by the Stripe CLI, see below |
| `EMAIL_*` | SMTP settings | Defaults use Mailpit. A real service: [docs/add-mailjet.md](docs/add-mailjet.md) |
| `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` | Google sign-in | Google Cloud console, see [docs/add-a-provider.md](docs/add-a-provider.md) |
| `GUEST_CSP_ORIGINS` | Origins of sign-in providers the guest site may contact | You, when you add a direct provider |
| `HMS_DB_NAME`, `HMS_ENVIRONMENT`, `HMS_SEED_DEMO` | Database name, environment, demo data on or off | Defaults in `.env.example` |

`start.ps1` warns when `STRIPE_API_KEY` is not a test key. Missing Stripe, mail or Google values do not stop the start.
A missing database or sign-in setting stops the apps with a message that names the setting, never its value.

## Payments with Stripe

Payments always go to the real Stripe, in test mode. There is no fake payment, no provider switch and no simulated
checkout. Use Stripe's test cards (https://docs.stripe.com/testing).

A booking is confirmed when Stripe says it is paid. Normally the webhook tells the API. If the webhook never arrives,
the API's hold worker asks Stripe itself shortly after the hold on the room ends, so a guest who closed the browser is
confirmed anyway, only a little later.

To receive real webhook events on your machine, run the Stripe CLI as an optional compose profile:

```powershell
./start.ps1 -WithStripeCli
docker compose logs hms-stripe-cli       # shows "Your webhook signing secret is whsec_..."
```

Copy that `whsec_...` value into `STRIPE_WEBHOOK_SECRET` in `.env` and run `./start.ps1 -WithStripeCli` again. The CLI
uses `STRIPE_API_KEY` and forwards events to `http://hms-api:8080/api/payments/stripe-webhook`. Stop it with
`docker compose --profile stripe stop hms-stripe-cli`. Webhook calls with a wrong signature are refused.

## Email

By default every mail goes to Mailpit (http://localhost:8025); nothing leaves your machine. Mail is sent from a queue
by the API, so a booking or cancellation never fails because mail does. With `EMAIL_HOST=` empty, sending is off and
Admin sees that. To send to real mailboxes, see [docs/add-mailjet.md](docs/add-mailjet.md).

## Sign-in

People sign in through Keycloak (realm `hms`). The demo accounts are `demo-admin` (role `Admin`) and `demo-user`
(role `User`). New guests register themselves. Give someone a staff role in the Keycloak admin console
(http://localhost:8180, realm `hms`, Users, Role mapping).

Google sign-in appears on the Keycloak page once `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` are set in `.env` and
`start.ps1` (or `scripts/Set-KeycloakRealm.ps1`) has run again. Other providers, or removing one:
[docs/add-a-provider.md](docs/add-a-provider.md). The provider list is in `config/auth.env` (sample:
`config/auth.env.example`); the admin client secrets are in `config/admin.env`.

## Upgrade an old database

Use this when you have the database of the earlier version of this application.

1. Point `.env` at it: `HMS_DB_NAME` is the database name, the server is the shared SQL Server. To bring a database
   from elsewhere, restore it there first (see [Backup and restore](#backup-and-restore)).
2. Run `./start.ps1`. When the database holds data and must be upgraded, it stops with exit code 2, changes nothing and
   starts no app. It prints the backup command.
3. Stop the apps (`docker compose stop`), make the backup (below), then run:

   ```powershell
   ./start.ps1 -BackupConfirmed
   ```

   Add `-ImportImages <folder>` with the old site's room photo folder (`wwwroot/RoomImages`); files are copied, never
   overwritten. Photos whose file is missing show a placeholder.
4. Optional: `HMS_DEFAULT_HOTEL_NAME` and `HMS_DEFAULT_HOTEL_TIME_ZONE` (an IANA name such as `Europe/Berlin`) in
   `.env` give the migrated hotel its name and time zone.

What the upgrade does, in steps that are each recorded in the database: it removes stored passwords,
gives rooms a hotel, turns orders into bookings with their statuses and writes a report. Old accounts stay; a person gets
theirs back by signing in through the provider with the same, verified email address. A failed step is named in the
output, the apps are not started, and you recover from the backup. Running the upgrade again changes nothing that
finished. Accounts that held the old `Admin` or `Developer` roles are listed in the report; re-grant roles in Keycloak.

The report holds email addresses and is never logged. Read it with:

```powershell
docker compose run --rm --no-deps --entrypoint cat hms-db-setup /data/reports/upgrade-report.md
```

## Backup and restore

The commands use the default database name and the shared SQL Server container `local-sql-server-db`. `sqlcmd` asks
for the password.

Backup (use a new file name each time, for example with the date and time):

```powershell
docker exec -it local-sql-server-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "BACKUP DATABASE [HotelManagementSystem] TO DISK = N'HotelManagementSystem_<timestamp>.bak' WITH COPY_ONLY, CHECKSUM"
```

Restore. Stop the apps first (`docker compose stop`):

```powershell
docker exec -it local-sql-server-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d master -Q "ALTER DATABASE [HotelManagementSystem] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [HotelManagementSystem] FROM DISK = N'HotelManagementSystem_<timestamp>.bak' WITH REPLACE, CHECKSUM; ALTER DATABASE [HotelManagementSystem] SET MULTI_USER;"
```

The backup file stays in the shared SQL Server's backup folder inside its volume. Room images are not in it: they are
in the volume `hms-images`, which you can copy out and back with a temporary container, for example
`docker run --rm -v hms-images:/data -v "${PWD}:/out" alpine tar czf /out/images.tgz -C /data .`.

## Tests

```powershell
dotnet test --solution HotelManagementSystem.slnx
```

Tests that need SQL Server are skipped unless `HMS_TEST_SQL` holds a server connection string without a database.

Browser tests run against the started application: `./scripts/Test-EndToEnd.ps1 -InstallBrowsers` the first time,
then `./scripts/Test-EndToEnd.ps1`. They read the demo passwords from `.env`.

## Troubleshooting

| Problem | Cause and fix |
|---|---|
| `Infrastructure repository not found` | Clone it next to this folder, or use `-InfrastructurePath` |
| `start.ps1` ends with exit code 2 | An existing database needs an upgrade. See [Upgrade an old database](#upgrade-an-old-database) |
| `Database setup failed` | The output names the failing step. Read the log above it, fix, run `./start.ps1` again; finished steps are skipped |
| An app is unhealthy or restarts | `docker compose logs hms-api hms-admin`. A missing setting is named there. `/health/live` answers when the process runs, `/health/ready` also needs the database |
| Checkout says payment is unavailable | `STRIPE_API_KEY` is empty or wrong. Set a test key and run `./start.ps1` |
| Paid, but the booking stays Pending | Wait for the hold worker (a short time after the hold ends) or start the Stripe CLI. Check `STRIPE_WEBHOOK_SECRET` matches the one the CLI printed |
| No mail in Mailpit | Is `EMAIL_HOST` set (not empty)? Is `mail` running (`docker ps`)? See `docker compose logs hms-api` |
| Sign-in fails or the page cannot be reached | Keycloak must run (http://localhost:8180). Run `./scripts/Set-KeycloakRealm.ps1` |
| A sign-in provider's page is blocked by the browser | Add its origin to `GUEST_CSP_ORIGINS` and run `./start.ps1` |
| Port 5101, 5102 or 5103 in use | Stop what uses it; the apps listen on 127.0.0.1 only |
| Settings in `.env` are ignored | Containers read them when created: run `./start.ps1` again. Wrap a value with `$` or `#` in single quotes |
| Room photos are missing after an upgrade | Run `./start.ps1 -ImportImages <old photo folder>` |
