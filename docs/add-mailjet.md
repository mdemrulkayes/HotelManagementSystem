# Send real email through Mailjet

By default all mail goes to the shared Mailpit inbox (http://localhost:8025) and never leaves your machine. To send to
real mailboxes, point the application at an SMTP service. Mailjet is described here; any SMTP service with STARTTLS
works the same way, because the application has one MailKit sender and only its settings differ.

Outside Development the application refuses `Email__Security=None`, so a real service always uses `StartTls`.

## At Mailjet

1. Create an account at https://www.mailjet.com and confirm your email address.
2. Add a sender: in the account settings, "Sender domains & addresses", add the address the mail should come from and
   confirm it through the mail Mailjet sends. For a domain, also add the DNS records Mailjet shows (SPF and DKIM);
   without them many mailboxes put the mail into spam. Mailjet refuses mail from a sender it has not validated.
3. Open "SMTP and SEND API settings" (under the account's "Transactional" or "Account settings" section; names change
   from time to time). Copy the API key and the Secret key. Mailjet may show the secret key only once: copy it now.
4. The SMTP server is `in-v3.mailjet.com`. Use port 587 with STARTTLS. The application does not support port 465
   (implicit TLS).

Free plans have daily and monthly sending limits; check the current limits on Mailjet's pricing page before relying
on it.

## In this repository

Put these into `.env`, which is git-ignored (single quotes protect `$` and `#`):

```
EMAIL_HOST=in-v3.mailjet.com
EMAIL_PORT=587
EMAIL_SECURITY=StartTls
EMAIL_USERNAME=<Mailjet API key>
EMAIL_PASSWORD=<Mailjet Secret key>
EMAIL_FROM_ADDRESS=<the validated sender address>
EMAIL_FROM_NAME='Your hotel name'
```

Then run `./start.ps1`, or only recreate the two apps that read the settings:

```powershell
docker compose up -d hms-api hms-admin
```

Settings are read at start, so the containers must be recreated; no rebuild is needed.

## Check that it works

1. Make a test booking and pay with a Stripe test card. The confirmation goes to the guest's address.
2. Look at the logs for send failures: `docker compose logs hms-api`. Messages that could not be sent are shown to
   Admin as failed; addresses and passwords are never logged.
3. Mailjet's "Message activity" page shows what it accepted.

Common causes of a failure: a sender address that is not validated, the API key and secret swapped, a wrong port, or
a network that blocks outgoing port 587. The application refuses to start when `EMAIL_USERNAME` is set without
`EMAIL_PASSWORD` (or the reverse), when `EMAIL_FROM_ADDRESS` is not an email address, or when the security is `None`
outside Development. The message names the setting, not its value.

## Switch sending off, or back to Mailpit

- Off: set `EMAIL_HOST=` (empty, but present in `.env`). Bookings and cancellations still work; the mail rows are
  marked as off and Admin sees that sending is off. Messages of that time are not sent later; later bookings are sent
  once a host is set.
- Mailpit: set the values of `.env.example` (`EMAIL_HOST=mailpit`, `EMAIL_PORT=1025`, `EMAIL_SECURITY=None`, empty
  user name and password) and recreate the apps.
