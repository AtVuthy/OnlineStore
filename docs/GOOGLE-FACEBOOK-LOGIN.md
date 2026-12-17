# Google and Facebook sign-in: step by step

Google and Facebook do not charge for sign-in: there is no fee per log-in and no monthly fee. You pay only for what any live shop needs anyway (domain, HTTPS hosting). The "Continue with Google / Facebook" buttons already exist in the site; they appear **only for the provider whose keys you fill in**.

Replace `shop.example.com` with your real site address everywhere below.

## Before you start (both providers)

1. The site must be on the internet with **HTTPS**. Neither provider accepts plain `http://` for a live site.
2. Have a **privacy policy page** with a public address, for example `https://shop.example.com/privacy`. Both providers ask for it.
3. The redirect address must be typed **exactly** (no extra `/` at the end):
   * Google: `https://shop.example.com/signin-google`
   * Facebook: `https://shop.example.com/signin-facebook`

## A. Google sign-in

1. Open <https://console.cloud.google.com/> and sign in with a Google account. Create a **New Project** and name it after your shop.
2. Go to **APIs & Services → OAuth consent screen**. Choose **External** and click Create.
3. Fill in the shop name, your support e-mail, the privacy policy link and your developer e-mail. Save.
4. On the **Scopes** step keep only the basic ones: `email`, `profile` and `openid`.
5. Under **Test users**, add your own e-mail so you can try it first. Save.
6. Go to **APIs & Services → Credentials → Create credentials → OAuth client ID**. Choose **Web application**.
7. Under **Authorized redirect URIs**, add `https://shop.example.com/signin-google`. You can also add `https://shop.example.com` under *Authorized JavaScript origins*. Click Create.
8. Copy the **Client ID** and the **Client secret**. Keep the secret private.
9. When you have tested it, go back to the consent screen and click **Publish app**. Until then only your test users can log in. Basic scopes usually need no long review.

## B. Facebook sign-in

1. Open <https://developers.facebook.com/> and log in. Register as a developer if it asks.
2. Click **My Apps → Create App**. Choose the option to authenticate users with Facebook Login (or **Consumer**, if that is what is offered). Name it after your shop.
3. In the app dashboard, add the product **Facebook Login** and choose **Web**.
4. Go to **Facebook Login → Settings**. Under **Valid OAuth Redirect URIs**, add `https://shop.example.com/signin-facebook`. Save.
5. Go to **App settings → Basic**. Copy the **App ID** and the **App Secret**.
6. On the same page fill in the **Privacy Policy URL**, an **app icon** and a **category**.
7. Test first in **Development** mode: you and the people you add as testers can log in.
8. When ready, switch the toggle at the top of the dashboard to **Live**. For basic name and e-mail this normally needs no App Review.

## C. Put the keys in the site

1. Open `appsettings.Production.json` on the server (in `C:\inetpub\OnlineStore\`, with Notepad run as Administrator).
2. In the `Account` section add (for Facebook, `ClientId` is the **App ID** and `ClientSecret` is the **App Secret**):

```json
"Account": {
  "Google": {
    "ClientId": "your-id.apps.googleusercontent.com",
    "ClientSecret": "your-google-client-secret"
  },
  "Facebook": {
    "ClientId": "your-facebook-app-id",
    "ClientSecret": "your-facebook-app-secret"
  }
}
```

3. Restart the site from an Administrator PowerShell:

```powershell
Restart-WebAppPool OnlineStore
```

4. Open the log-in page. **Continue with Google** and **Continue with Facebook** appear for the providers you filled in.

Never commit real keys to Git. Keep them only in `appsettings.Production.json` on the server (and in your backup of that file).

## D. Test it

1. Click each button and log in. The first time, the site asks the person to confirm their name, phone, province and whether they buy or sell.
2. Click **Cancel** on the Google or Facebook screen. You should land back on the log-in page with a message.
3. Log in with a Google or Facebook account that has the same e-mail as an existing user. Check that you get the account you expect and not a duplicate.
4. Admins and sellers still need two-step login after using Google or Facebook.

## If something goes wrong

| Message or problem | Fix |
|---|---|
| Google: `redirect_uri_mismatch` | The redirect address in Google does not match exactly. Check `https`, spelling and the trailing `/`. |
| Facebook: "URL blocked" | The address is not in **Valid OAuth Redirect URIs**, or the site is not on HTTPS. |
| Only you can log in | Google is still in *Testing* or Facebook is still in *Development* mode. Publish it or switch to Live. |
| A button does not appear | The `ClientId` or secret is empty, or the app pool was not restarted. |
| Works locally, fails on the server | The keys or the redirect address belong to the wrong domain. |

## Testing without real keys (Development only)

Set `"ClientId": "Simulator"` for Google or Facebook in `appsettings.Development.json`. The button opens a local test page where you type any e-mail. It works only when `ASPNETCORE_ENVIRONMENT=Development`; on a real server it is ignored and a warning is logged.

See also: *Logging in: e-mail confirmation, two-step login, Google and Facebook* in [DEPLOY-WINDOWS.md](../deploy/DEPLOY-WINDOWS.md) and in the README.

> The provider screens and menu names change from time to time. If a label differs, follow the provider's current screen.
