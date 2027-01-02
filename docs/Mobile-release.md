# Releasing the Android app

The Android app is built, signed and published in the cloud by GitHub Actions, in `.github/workflows/release-android.yml` (**Release Android app** on the Actions tab). It has its own version, separate from the desktop's, and its own tags, which start with `mobile-v`, so a desktop release never builds the phone app and a phone release never builds the desktop.

The setup further down has to be done once, by hand, before the first release.

## Releasing a version

1. Set the new version in `ApplicationDisplayVersion` in `ArgoBooks.Mobile/ArgoBooks.Mobile.csproj`. It is three numbers, such as `1.2.0`; the second and third must stay below 100.
2. Commit and push.
3. Tag the commit and push the tag:

   ```
   git tag mobile-v1.2.0
   git push origin mobile-v1.2.0
   ```

   The tag must be `mobile-v` followed by `ApplicationDisplayVersion` exactly, or the run stops with "Version mismatch".
4. Wait for the run to finish, about 20 minutes. The bundle goes to Play's **Internal testing** track and to a GitHub pre-release named after the tag.
5. Install it from the internal testing link on a phone and check it.
6. To ship it, open the app in Play Console, go to **Test and release**, **Testing**, **Internal testing**, open the release and choose **Promote release**, then **Production**. Play reviews it before it goes out, usually within a day or two.

**Run workflow** on the Actions tab builds the bundle from any branch without publishing it anywhere. It appears under **Artifacts** on the run's Summary page as `android-aab`. If the signing secrets are not set yet, that bundle ends in `-UNSIGNED` and Play refuses it; a tag always stops when they are missing.

## What the workflow does

| Job | What it does |
|---|---|
| Tests | Checks the tag against the version, then runs `ArgoBooks.Mobile.Tests` |
| Build the app bundle | Installs .NET as `ArgoBooks.Mobile/global.json` pins it, Java 21 and the Android workload, then builds a Release app bundle for 64-bit Arm and Intel phones, signed with the upload key, and checks the signature |
| GitHub release | Only for a tag: attaches the bundle to a pre-release, which never becomes the repository's latest release |
| Google Play internal testing | Only for a tag, and only when the `PLAY_UPLOAD` variable is `true`: uploads the bundle to the internal testing track and makes it available to the testers at once |

Play needs every upload's version code to be higher than the last. The workflow works it out from the version, major times 10,000 plus minor times 100 plus patch, so `1.2.3` is `10203`. It rises with every new version and stays the same if a run is repeated.

Production is never reached automatically: promoting a release from internal testing is always done in Play Console.

## One-time setup

Only you can do these, in this order.

1. **Create the app in Play Console.** At play.google.com/console choose **Create app**, name it Argo Books, choose **App**, **Free**, and accept the declarations. If this needs a new developer account, Google charges a one-time \$25 USD, about \$35 CAD. A personal account made after November 2023 must also run a closed test with at least 12 testers for 14 days in a row before it can publish to production; an organization account skips that.
2. **Add the signing secrets to GitHub** (step 6 below lists them), so the workflow can sign.
3. **Make the first release by hand.** Google Play's upload service cannot add the first build of a new app, so the first bundle has to be uploaded in Play Console. Push the first tag, `mobile-v1.0.0`, with `PLAY_UPLOAD` not set yet, and download `ArgoBooks-Android-1.0.0.aab` from the GitHub pre-release it makes. In Play Console go to **Test and release**, **Testing**, **Internal testing**, choose **Create new release**, upload that file, and roll it out.
4. **Accept Play App Signing.** On that first upload Play offers to look after the app's signing key; accept the default, in which Google makes and keeps the key that phones see. The key on this computer is then only the upload key, which proves to Google that an upload came from you. Check it under **Test and release**, **Setup**, **App signing**: the upload key's certificate is listed there.
5. **Create a Google Cloud service account with Play Console access.**
   1. At console.cloud.google.com create a project, or use an existing one, and enable the **Google Play Android Developer API** for it.
   2. Go to **IAM & Admin**, **Service accounts**, choose **Create service account**, name it `github-play-upload`, and finish without giving it any Google Cloud roles.
   3. Open the new account, go to **Keys**, choose **Add key**, **Create new key**, **JSON**. A `.json` file downloads; it is the `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` secret.
   4. In Play Console go to **Users and permissions**, choose **Invite new users**, and enter the service account's email address (it ends in `iam.gserviceaccount.com`). Under **App permissions** add Argo Books and allow **Release apps to testing tracks**. Send the invitation; a service account needs no acceptance.
6. **Add the GitHub secrets.** On GitHub open the repository, then **Settings**, **Secrets and variables**, **Actions**, and on the **Secrets** tab add each of these with **New repository secret**:

   | Secret | What it holds |
   |---|---|
   | `ANDROID_KEYSTORE_BASE64` | The upload key file in base64: the whole of `keystore-base64.txt` |
   | `ANDROID_KEYSTORE_PASSWORD` | The store password from `passwords.txt` |
   | `ANDROID_KEY_ALIAS` | `upload` |
   | `ANDROID_KEY_PASSWORD` | The key password from `passwords.txt` |
   | `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` | The whole text of the service account's `.json` file |

7. **Switch on the Play upload.** On the same page's **Variables** tab choose **New repository variable**, name it `PLAY_UPLOAD` and set it to `true`. From the next tag on, every release goes to internal testing by itself. Delete the variable, or set it to anything else, to stop the uploads.

Once the service account's `.json` is saved as a secret, delete the downloaded file.

## The upload key

The upload key and its passwords live in `Desktop\Keys and certificates\Argo Books Android\`:

- `argobooks-upload.jks`: the key itself, alias `upload`, valid for 10,000 days
- `passwords.txt`: the store password, the key password and the alias
- `keystore-base64.txt`: the key in base64, ready to paste as `ANDROID_KEYSTORE_BASE64`

None of it belongs in the repository. Keep a copy somewhere safe away from this computer as well.

If the key is lost or leaked, the app is not lost, because Google holds the real signing key: in Play Console go to **Test and release**, **Setup**, **App signing** and choose **Request upload key reset**. Google asks for a new upload certificate and takes a few days to switch to it. Until then no new version can be uploaded.

## Building a signed bundle on this computer

Rarely needed, since GitHub builds every release. From the `ArgoBooks.Mobile` folder, so its `global.json` picks .NET 10, in PowerShell with the two passwords from `passwords.txt` put in the environment first (`$env:ANDROID_KEYSTORE_PASSWORD = '...'`, the same for `ANDROID_KEY_PASSWORD`), so they never appear in the command:

```powershell
dotnet publish ArgoBooks.Mobile.csproj -c Release -f net10.0-android -o $env:TEMP\argo-aab `
  -p:ApplicationDisplayVersion=1.2.0 -p:ApplicationVersion=10200 `
  "-p:AndroidSigningKeyStore=$HOME\Desktop\Keys and certificates\Argo Books Android\argobooks-upload.jks" `
  -p:AndroidSigningKeyAlias=upload `
  -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD -p:AndroidSigningKeyPass=env:ANDROID_KEY_PASSWORD
```

The bundle is `com.argorobots.argobooks-Signed.aab` in that folder. Debug builds are unchanged by any of this: they still make an APK for the emulator, signed with the SDK's own debug key.

## Store listing

The icon, the listing text and the answers for Play Console's App content forms are in `ArgoBooks.Mobile/Store/google_play/`; its `README.txt` says where each goes and which pictures are still to be made.

# Releasing the iPhone app

The iPhone app is built, signed and sent to TestFlight by `.github/workflows/release-ios.yml` (**Release iPhone app** on the Actions tab). It ships under the Android app's version and the same `mobile-v` tags, so one tag releases the same version on both phones.

## Releasing a version

1. Set the version and push the tag exactly as for Android above. The iPhone build reads `ApplicationDisplayVersion` from `ArgoBooks.Mobile/ArgoBooks.Mobile.csproj` too.
2. Wait for **Release iPhone app** to finish, about 30 minutes. With `IOS_UPLOAD` set to `true` the build goes to App Store Connect, and shows under **TestFlight** about half an hour later.
3. Install it through TestFlight on an iPhone and check it.
4. To ship it, open the version page in App Store Connect, pick that build, and choose **Add for Review**. Apple usually answers within a day or two.

**Run workflow** on the Actions tab builds the app unsigned from any branch, without sending it anywhere, to check that it compiles. The app appears under **Artifacts** as `ios-app-unsigned`; it cannot be installed on a phone.

## What the workflow does

| Job | What it does |
|---|---|
| Tests | Checks the tag against the version, then runs `ArgoBooks.Mobile.Tests` |
| Build the app | On GitHub's Xcode 27 Mac image: installs .NET as `ArgoBooks.Mobile.iOS/global.json` pins it and the iOS workload, picks the Xcode version the workload needs, builds the widgets and the share screen in Swift (`Native/build.sh`), then builds the app. For a tag with `IOS_UPLOAD` set to `true` it signs everything, makes the profiles (`Signing/provision.py`) and uploads to TestFlight |

Apple needs every upload's build number to be higher than the last, so it is the workflow's run number, which rises with every run. The version shown on the App Store is `ApplicationDisplayVersion`.

The Xcode 27 image is used because Apple asks for apps built with the iOS 27 SDK from April 2027, and only that image has it. The repository is public, so its minutes cost nothing.

The App Store is never reached automatically: sending a build for review is always done in App Store Connect.

## One-time setup

1. **Do the App Store Connect steps** in `ArgoBooks.Mobile.iOS/Store/app_store/README.txt`: register the App Group and the three app ids, then create the app record.
2. **The secrets.** These are already set: `IOS_DIST_P12` (the Apple Distribution certificate and its key, in base64), `IOS_DIST_P12_PASSWORD`, and the `APPLE_API_KEY_P8`, `APPLE_API_KEY_ID`, `APPLE_API_ISSUER_ID` and `APPLE_TEAM_ID` the games use. The certificate comes from `Desktop\Keys and certificates` and expires on 28 November 2027; after renewing it, set `IOS_DIST_P12` and `IOS_DIST_P12_PASSWORD` again.
3. **Switch on the upload.** Add the repository variable `IOS_UPLOAD` set to `true`, the same way as `PLAY_UPLOAD`. Delete it to stop the uploads.
4. **The website file for links.** The website must serve `https://argorobots.com/.well-known/apple-app-site-association` (and the same on `www.argorobots.com`) so that `https://argorobots.com/app/...` links open the app. Its content is in the App Store README.
