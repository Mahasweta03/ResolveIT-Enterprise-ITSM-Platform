# Android app

The app contains the pages of the website (`resolveit-client`) in an Android project made with [Capacitor](https://capacitorjs.com/) 6. All roles and features are the same. The app needs Android 8 or later and a connection to a ResolveIT server.

## Build

Needs Node.js and Android Studio with Android SDK 34.

```powershell
npm install --prefix resolveit-client   # Once
python scripts/build_android.py
```

The result is `resolveit-client/android/ResolveIT-test.apk`. Build again after changing the website. The first build downloads several hundred MB.

## Try it on a phone over Wi-Fi

The phone and the PC must be on the same private Wi-Fi. There is no HTTPS here, so passwords cross that network unencrypted. Never do this on public Wi-Fi or with real accounts.

1. Start the API so that other devices can reach it:

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = 'Development'
   dotnet run --project src/ResolveIT.Api --no-launch-profile --urls http://0.0.0.0:5156
   ```

2. Let the phone through the Windows firewall. Once, at home, in PowerShell as administrator. The first line marks the Wi-Fi as a private network, because Windows usually blocks the API on public ones:

   ```powershell
   Set-NetConnectionProfile -InterfaceAlias 'Wi-Fi' -NetworkCategory Private
   New-NetFirewallRule -DisplayName 'ResolveIT phone test' -Direction Inbound -Protocol TCP -LocalPort 5156 -RemoteAddress LocalSubnet -Profile Private -Action Allow
   ```

   To close it again: `Remove-NetFirewallRule -DisplayName 'ResolveIT phone test'`

3. Copy the APK to the phone, open it there and allow the installation.
4. Find the address of the PC with `ipconfig` (IPv4 Address), and enter it in the app with the port, for example `192.168.0.100:5156`.

If the app does not connect, open `http://<address>:5156/health/ready` in the browser of the phone. It must show `Healthy`.

## How it differs from the website

- **Sign-in:** the app sends the header `X-ResolveIT-Client: app` and receives the session token, because the cookie of the website does not work on another origin. The token is stored in the private storage of the app, which is not backed up. It expires like a website session, and signing out makes it invalid.
- **Downloads** open the share window of the phone.
- **Server address:** asked at the first start. **Change server** is on the sign-in page.
- Links in emails open the website, not the app.

## Before real users get it

- Put the server online with HTTPS, see [DEPLOYMENT.md](DEPLOYMENT.md). Only the test version accepts servers without HTTPS.
- Build a signed release version. Keep the signing key safe and out of Git: without it, the app cannot be updated.
- Google Play requires a newer Android version than SDK 34 for new apps. Update Capacitor first, which also needs a newer Android Studio.
- An iPhone version needs a Mac with Xcode: `npx cap add ios`. The API already accepts it.
