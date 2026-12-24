# Add a sign-in provider

The applications know only OpenID Connect providers listed in `config/auth.env`. There are two ways to add one.

| Way | Use it for | What changes |
|---|---|---|
| Brokered through Keycloak (recommended) | Google, GitHub, Facebook, SAML and other social or company sign-ins | Keycloak only. No application setting or code changes |
| Direct | Microsoft Entra ID, Auth0, Okta with a custom authorization server, another Keycloak | `config/auth.env`, `config/admin.env`, `.env` |

A direct provider must allow a public client with PKCE, issue signed JWT access tokens for this API's audience, and
put the email, whether it is verified, and a role claim into the access token. A provider that cannot do this is added
through Keycloak.

## Google sign-in

Google is brokered through Keycloak and already defined in `infra/keycloak/hms-realm.json`. It needs your own keys.

### In the Google Cloud console

1. Open https://console.cloud.google.com and create or choose a project.
2. Open "Google Auth Platform" (formerly "OAuth consent screen"). Under "Branding" enter the application name and a
   support email address.
3. Under "Audience" choose "External". While the app is in testing, add every Google account that will sign in under
   "Test users".
4. Under "Data access" keep the basic scopes only: `openid`, `email`, `profile`.
5. Under "Clients" choose "Create client" and the type "Web application".
6. Under "Authorized redirect URIs" add exactly `http://localhost:8180/realms/hms/broker/google/endpoint`. No
   JavaScript origin is needed.
7. Create the client and copy the client ID and the client secret. Google may show the secret only once.

Menu names in the console change from time to time.

### In this repository

1. Put the two values into `.env`, which is git-ignored:

   ```
   GOOGLE_CLIENT_ID=<client id>
   GOOGLE_CLIENT_SECRET=<client secret>
   ```

2. Run `./start.ps1`, or only `./scripts/Set-KeycloakRealm.ps1` if the application is already running.

The Keycloak sign-in page now has a "Google" button. Empty either value and run the script again to remove it.

### What happens at sign-in

- A new person gets a Keycloak account with their Google name and email, and no role, so they are a `User`.
- If a Keycloak account with the same email exists, the person must prove they own it (by a mail link or by signing in
  to it) before the two are joined. Accounts are never joined automatically.
- Staff access needs the role `Admin` or `Developer`, given by an administrator in the Keycloak admin console.

## Another provider through Keycloak

In the admin console (http://localhost:8180), realm `hms`, open "Identity providers", add the provider and enter the
client ID and secret it gave you. Register the redirect URI that Keycloak shows on that page.

- Turn "Trust email" on only for a provider that verifies email addresses. With it on for one that does not, a person
  could claim somebody else's address.
- Keep the first login flow `first broker login`. Do not set up automatic linking.
- The realm script leaves providers added by hand untouched.

## A direct provider

Example key `entra`. The key is permanent: accounts are linked to it, so do not rename it later.

### At the provider

| Register | Settings |
|---|---|
| The API | An audience (identifier) for access tokens |
| Guest client | Public, authorization code with PKCE. Redirect `http://localhost:5103/authentication/login-callback`, sign-out redirect `http://localhost:5103/authentication/logout-callback`, allowed origin `http://localhost:5103` |
| Admin client | Confidential, authorization code with PKCE. Redirect `http://localhost:5102/signin-oidc/entra`, sign-out redirect `http://localhost:5102/signout-callback/entra` |
| Roles | Values `Admin`, `Developer`, `User`, or any values you map with `RoleMappings` |

For the API reference page also allow `http://localhost:5101/swagger/oauth2-redirect.html` on the guest client. It
uses the client of the first provider in the list.

### In this repository

1. Add the lines to `config/auth.env`. Samples for Entra ID, Auth0 and Okta are at the end of
   `config/auth.env.example`.
2. Add the admin client secret to `config/admin.env`, never to `auth.env`:

   ```
   Authentication__Providers__entra__AdminClientSecret='<secret>'
   ```

3. Add the provider's origin to `.env`, keeping the ones you still use:

   ```
   GUEST_CSP_ORIGINS='http://localhost:8180 https://login.microsoftonline.com'
   ```

4. Run `./start.ps1`. A missing required setting stops the API and the admin site with a message naming it
   (`docker compose logs hms-api hms-admin`).

| Setting (`Authentication__Providers__<key>__`) | Required | Default |
|---|---|---|
| `DisplayName`, `Authority`, `Audience`, `GuestClientId`, `AdminClientId`, `RoleClaim` | yes | |
| `AdminClientSecret` | yes, admin site only | |
| `MetadataAddress` | no | `<Authority>/.well-known/openid-configuration` |
| `Scopes` | no | `openid profile email` |
| `AdminScopes` | no | the value of `Scopes` |
| `EmailClaim`, `EmailVerifiedClaim`, `NameClaim` | no | `email`, `email_verified`, `name` |
| `RoleMappings__<provider value>` | no | `Admin`, `Developer`, `User` map to themselves |
| `AccountUrl`, `SupportsRegistration` | no | none, `false` |

`Authority` must equal the issuer in the provider's tokens, character by character (mind a trailing slash). Outside
the Development environment only `https` addresses are accepted.

The admin site renews its session with a refresh token. Entra ID, Auth0 and Okta issue one only for the scope
`offline_access`; without it an admin session ends with its first access token. Set it in `AdminScopes`, not in
`Scopes`, so that the browser of a guest does not receive a long-lived token. The renewal must also return an ID token.

## Remove Keycloak or another provider

Delete its lines from `config/auth.env` and from `config/admin.env`, then run `./start.ps1`. At least one provider
must remain. People who signed in through the removed provider are linked again by their verified email when they
sign in through another one, unless the account is already tied to a different identity of that provider.
