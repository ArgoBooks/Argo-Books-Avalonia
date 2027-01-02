# Argo Books Mobile (iPhone)

The Argo Books companion app for iPhone. It is the same app as the Android one: every screen lives in `ArgoBooks.Mobile.UI`, and this project is only the iPhone head, with the app delegate, the iPhone versions of the phone services in `Services/`, `Info.plist`, the entitlements and the icon.

What the head adds around the screens:

- **Receipt scanner** (`Services/IosDocumentScanner.cs`): Apple's document camera (VisionKit), which finds the page edges and straightens it, with JPEG pages and a PDF. It falls back to a plain camera photo where VisionKit is not available. Pairing uses an AVFoundation QR reader (`Services/IosQrScanner.cs`).
- **Photo and file pickers** (`Services/IosFilePicker.cs`): the system photo picker, which needs no photo library permission, and the Files picker for PDFs and images. HEIC photos are turned into JPEGs on the phone.
- **Share screen** (`Native/Share/`): a share extension that takes photos and PDFs from other apps, leaves them in the App Group folder and opens the app's import screen. Files opened in Argo Books from Files or Mail land on the same import screen.
- **Quick actions and Control Center**: touch and hold the icon for Scan receipt, Add expense and New invoice. On iOS 18 and later a Scan receipt button can be added to Control Center. All of them open `argobooks://` links, checked against the list in `ArgoBooks.Mobile.UI/Platform/ExternalLinks.cs`, which also accepts `https://argorobots.com/app/...` links.
- **Widgets** (`Native/Widgets/`, Swift and WidgetKit): the glance widget (owed to you, money in this month) and the quick actions widget, matching Android's. They read `widgets/summary.json` in the App Group folder, which the app writes when the books change, so the widgets never touch the encrypted books.
- **Sending in the background** (`Background/BackgroundSending.cs`): BGTaskScheduler sends items saved offline once the phone has a connection again, and the app syncs every time it is opened.
- **Secure storage**: the books' key and the sign-in token live in the Keychain, readable only after the phone is first unlocked, and never restored onto another phone. The app's data folder is left out of iCloud backups too, and the app switcher shows the launch screen instead of the books.

The minimum iOS version is 17, and the app is iPhone only.

## Building

The iPhone app cannot be built on Windows, so it is not in `ArgoBooks.sln` and nothing on Windows builds it. GitHub builds it on a Mac with Xcode 27, in `.github/workflows/release-ios.yml`; **Run workflow** on the Actions tab makes an unsigned build of any branch to check that it compiles. Releasing is in `docs/Mobile-release.md`, and the App Store pages and answers are in `Store/app_store/`.

On a Mac with .NET 10, the iOS workload and Xcode 27:

```
bash Native/build.sh 1.0.0 1 simulator
dotnet build ArgoBooks.Mobile.iOS.csproj -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64
```

`Native/build.sh` builds the widgets, the share screen and the small framework the app uses to refresh the widgets, with XcodeGen from `Native/project.yml`. Without it the app still builds, just without those three.

## Signing

The release run signs with the Apple Distribution certificate in the `IOS_DIST_P12` secret. `Signing/provision.py` uses the App Store Connect API key the games use to register the three bundle ids (`com.argorobots.argobooks`, `.widgets`, `.share`) and make their App Store profiles on each run. The App Group `group.com.argorobots.argobooks` must be added to all three by hand once, as `Store/app_store/README.txt` describes, because Apple's API cannot do it.
