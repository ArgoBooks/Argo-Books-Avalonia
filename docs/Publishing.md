# Publishing Argo Books

Tools, keys and accounts need setting up once first, see [One-time release setup](setup/OneTimeReleaseSetup.md).

Every build lands in the repo's `publish\` folder. All four platforms end up there on the Windows PC before going live.

## Before You Build

1. Update the version number in `Directory.Build.props`
2. Run all tests: `dotnet test ArgoBooks.Tests`

## Windows

From the repo root:

```powershell
powershell -File packaging\windows\build-release.ps1
```

This builds, signs and packages the app, and puts the installer at `publish\ArgoBooks-<version>-win-Setup.exe`.

## Linux

The Linux build runs in the cloud via GitHub Actions.

### Build and package

1. Make sure the version branch with your changes is pushed to GitHub.
2. Go to the repo's **Actions** tab on github.com and select **Build Linux AppImage** in the left sidebar.
3. Click **Run workflow**, choose the branch to build from, and click the green **Run workflow** button.
4. Wait for the run to finish (about 5 minutes), then open the run's **Summary** page (not the job log) and scroll to the **Artifacts** section at the bottom. You may have to refresh the page.
5. Download the artifact `.zip` and extract it into the repo's `publish\` folder.
6. To test it on a Linux VM, first make it executable:

   ```bash
   chmod +x ArgoBooks-X.X.X-linux-x64.AppImage
   ```

   Without this, double-clicking does nothing (silently). This only affects local testing; end users always have to mark downloaded AppImages executable regardless of how we build them, since browser downloads never preserve the executable bit.

To build it by hand instead, see [Linux manual build](setup/LinuxManualBuild.md).

### Linux runtime dependencies

The AppImage is self-contained (.NET runtime is bundled), but it depends on system libraries that are pre-installed on all standard desktop Linux distros (Ubuntu, Fedora, Linux Mint, etc.). End users should not need to install anything.

If you're testing on a minimal VM that's missing packages:

```bash
sudo apt install libgtk-3-0 libwebkit2gtk-4.0-37 libsecret-tools policykit-1
```

## macOS

The macOS build also runs in the cloud via GitHub Actions, on GitHub's Mac machines, so no Mac is needed. It builds Apple Silicon and Intel, signs and notarizes both with the Apple secrets from [One-time release setup](setup/OneTimeReleaseSetup.md#signing-and-notarizing-on-macos), and packages them with `packaging/macos/build-app.sh`.

### Build and package

1. Make sure the version branch with your changes is pushed to GitHub.
2. Go to the repo's **Actions** tab on github.com and select **Build macOS app** in the left sidebar.
3. Click **Run workflow**, choose the branch to build from, and click the green **Run workflow** button.
4. Wait for the run to finish (about 6 minutes, plus a few minutes per chip while Apple notarizes), then open the run's **Summary** page and scroll to the **Artifacts** section at the bottom.
5. Download the artifact `.zip` and extract it into the repo's `publish\` folder. It holds `ArgoBooks-<version>-osx-arm64.zip`, `ArgoBooks-<version>-osx-x64.zip`, the matching `.dmg` disk images and the `velopack\osx-arm64` and `velopack\osx-x64` folders.

If the artifact's name ends in `-UNSIGNED`, the Apple secrets were missing, and the Summary page says so at the top. macOS reports a downloaded copy of it as damaged, so it is only for testing and must never be shipped. If only some of the secrets are set, the run stops and names the missing ones.

To build Linux and macOS in one go, run **Build release** instead. It runs both workflows, and its `ArgoBooks-<version>-linux-and-macos` artifact holds everything for `publish\` apart from Windows. The Linux and macOS artifacts listed beside it hold the same files split by platform.

To build it on a Mac by hand instead, see [macOS manual build](setup/MacManualBuild.md).

### What the .app bundle is

A `.app` is a directory that Finder displays as one icon:

```
Argo Books.app/
  Contents/
    Info.plist              bundle id, version, icon name, minimum macOS
    MacOS/                  the dotnet publish output, plus Velopack's updater
      Argo Books
    Resources/
      argo-logo.icns
```

It is the macOS counterpart of the AppDir the Linux script builds. `Info.plist` and `ArgoBooks.entitlements` live in `packaging/macos/`; the version placeholder in `Info.plist` is substituted at build time.

### Gotchas

- **The entitlements are load-bearing.** Notarization requires the hardened runtime, which by default blocks the JIT, unsigned executable memory, and loading the bundled native libraries. Drop any entry from `packaging/macos/ArgoBooks.entitlements` and the app is killed at launch with no useful message.
- **Every nested native library is signed individually.** `codesign --deep` silently misses them.
- **The bundle name and `CFBundleExecutable` must both stay `Argo Books`.** The website, the Homebrew cask and the update package all expect that name.

## Going Live

Everything here happens once all four platforms are built and sitting in `publish\` on the Windows PC, in this order.

1. Sign the release, so installed copies of the app trust the update:

   ```powershell
   powershell -File packaging\sign-release.ps1 -Website "C:\laragon\www\argo-books-website"
   ```

   It also puts the files the website needs into the website repo. It stops if anything is missing or the builds are from different versions.

   Check the build times it prints are all from today's builds.

2. Send the Windows installer to McAfee, which otherwise quarantines each new release. McAfee allowlists the exact file it is sent, by its SHA-256 hash, so submit `publish\ArgoBooks-<version>-win-Setup.exe` itself. A zip would only allowlist the zip, and the files in `publish\win-x64` are not the signed ones that get installed.

   In the details, give the installer's hash and the installed app's. The app is the signed `Argo Books.exe` inside the update package:

   ```powershell
   Get-FileHash publish\ArgoBooks-<version>-win-Setup.exe
   Add-Type -AssemblyName System.IO.Compression.FileSystem
   $package = [IO.Compression.ZipFile]::OpenRead("$PWD\publish\velopack\win\ArgoBooksApp-<version>-full.nupkg")
   [IO.Compression.ZipFileExtensions]::ExtractToFile($package.GetEntry('lib/app/Argo Books.exe'), "$env:TEMP\Argo Books.exe", $true)
   $package.Dispose()
   Get-FileHash "$env:TEMP\Argo Books.exe"
   ```

   Submit on McAfee's [Dispute Detection & Allowlisting](https://www.mcafee.com/en-us/consumer-support/dispute-detection-allowlisting.html) page. The page may hang after Submit. McAfee emails once the file is allowlisted, usually within two business days.

3. Regenerate the translations for the new version's strings (see `tools/ArgoBooks.Translations/README.md`):

   ```powershell
   $env:AZURE_TRANSLATOR_REGION = "canadacentral"
   $env:AZURE_TRANSLATOR_KEY = "your-api-key"
   cd tools/ArgoBooks.Translations
   dotnet run -- --translate
   ```

   The JSON files land in `tools/ArgoBooks.Translations/languages/`, ready to upload in step 6.

4. In the website repo, add an entry for the new version to the What's New page (`whats-new/index.php`).

5. Before going live, run the freshly built Argo Books on all operating systems and test a couple of major features such as the receipt scanner to ensure things work.

6. Upload with FileZilla, using the list the signing script printed in step 1. Add a `languages/` subfolder holding the JSON files from step 3 to the new `resources/downloads/<version>/` folder.

7. Once the upload has finished, commit everything in the website repo from steps 1 and 4 together, and push to `main`. The website's download buttons switch to the new version once this deploys.

8. Check the website repo's **Verify Velopack release** workflow on GitHub. The push in step 7 starts it, and it fails if any file is missing, damaged, or not signed properly.

The release is now live. Existing installs will show the "A new version is available" banner the next time they check for updates. Test the auto-update by opening the previous version of the app and letting it update, then confirm the new version opens. Once that works, the release is done.

The previous release's `.nupkg` files in `resources/updates/` on the server can be deleted a few days later.

2.0.21 was released with extra one-time steps to move everyone off the old installer, described in [The bridge release](setup/BridgeRelease.md).

## After the Release: The Stores

Neither store builds the app. Both point at the files already uploaded in step 6, so these only work once the release is live.

### Microsoft Store

The [listing](https://apps.microsoft.com/detail/xpdmdvrxj0xs0m?cid=PCCongratsBnr&hl=en-US&gl=CA) carries a URL to one specific installer, not a "latest" link, so every release needs it repointed.

1. Open the app in Partner Center and go to **Packages**.
2. Click the package ID in the list, then find the **Package URL** field, and point it at the new version.

   `https://argorobots.com/resources/downloads/<version>/ArgoBooks-<version>-win-Setup.exe`

   It has to be the static file and it has to name a version. The malware scan, the signing check and package validation all run against one specific binary, so a URL that moved would mean customers get a file Microsoft never reviewed. That is why there is no way to have it follow the newest build, and why this step exists.

   The silent install parameter is `--silent`.
3. Run **Package validation**. Malware and code signing are the two that must pass.
4. Submit. Review has run in under a day in practice against a stated three business days.

### Homebrew

The cask lives on GitHub in [Homebrew's own repo](https://github.com/Homebrew/homebrew-cask/blob/main/Casks/a/argo-books.rb) and pins the version and the SHA256 of both macOS archives, so a release needs a pull request. This has to be done from a Mac.

```
brew bump-cask-pr --version <version> argo-books
```

That reads the new archives, computes both hashes, commits and opens the PR by itself.

The cask file itself is not kept in this repo, because Homebrew's repo owns it and `brew bump-cask-pr` edits their clone, not ours. A second copy here would only drift.

Three things before touching it:

- `livecheck` reads the version from `https://argorobots.com/resources/updates/release.json`. Leave it alone.
- Each push to a cask PR runs three macOS CI jobs that install and launch the app, so three phantom macOS devices appear in telemetry.
- The `zap trash:` list mirrors the app's own data locations. Renaming `ApplicationName` in `ArgoBooks.Core/Platform/MacPlatformService.cs`, or changing the bundle ID, means the cask needs a pull request of its own, separate from a version bump.

## Once a Year: Province and State Flags

The province and state pickers show a flag for each region, stored in `ArgoBooks/Assets/RegionFlags` and named by ISO code (for example `DE-BY.png`). Region flags rarely change: a US state redesigns one every year or two, and countries occasionally merge or split regions. Check them once a year, not every release.

1. Run the downloader. It reads the regions from `ArgoBooks/Data/Regions.cs`, looks up each one's current flag on Wikidata, and rewrites the PNGs to match the country flags:

   ```powershell
   dotnet run --project C:\Users\evand\Desktop\Argo-Books-Avalonia\tools\ArgoBooks.RegionFlags
   ```

2. Look through the changed images in the Git diff before committing. Wikidata is edited by the public, so a changed flag is usually a real redesign but can be a proposed design or vandalism.

Run it again whenever a region is added to or removed from `Regions.cs`. Where a region has no flag, the downloader takes its coat of arms, then its logo. Irish counties take their coats of arms first, because the flags listed for them are sports colours. A region with none of these shows its country's flag in the picker.

## Notes

If anything is rebuilt after signing, run `sign-release.ps1` again. Rerunning it is always safe.

To check one file's signature by hand, pass the contents of its `.sig` file to `--verify`:

```powershell
netsparkle-generate-appcast --verify "publish\velopack\linux\ArgoBooksApp-2.0.22-linux-full.nupkg" --signature (Get-Content "publish\velopack\linux\ArgoBooksApp-2.0.22-linux-full.nupkg.sig")
```

Note it prints `Signature valid` or `Signature invalid` and exits 0 either way, so read the text rather than the exit code.

To test an update without real users seeing it, build with `build-release.ps1 -Sandbox`, sign with `sign-release.ps1 -Sandbox -KeyPath <sandbox key folder>`, and upload to `resources/updates-sandbox/` on dev.argorobots.com. Only Debug builds check there.

## Flathub and Snapcraft

`packaging/flathub/` holds AppStream metainfo, a desktop entry, a MIME type and an icon under the id `com.argorobots.ArgoBooks` (argobooks.com belongs to a domain squatter, so the Flatpak id uses the real domain, argorobots.com).

**Flathub submission must be done by hand.** Flathub's policy (see AGENTS.md in github.com/flathub/flathub) prohibits AI-generated manifests outright, even when disclosed, and prohibits AI agents opening or automating submission pull requests. So: write the Flatpak manifest yourself from the Flathub docs, build and test the Flatpak on a Linux machine, record the short video the PR template asks for, open the PR against the `new-pr` branch of github.com/flathub/flathub yourself, and disclose in the PR that the metainfo and desktop files in this folder were AI-assisted. The released AppImage URL and its sha256 are what the manifest wraps; compute the hash with `sha256sum` on the downloaded file.

`packaging/snap/` holds `snapcraft.yaml` plus `gui/`. The **Build and publish snap** workflow packages the released AppImage and uploads it to the Snap Store's stable channel. The website blocks datacenter IPs, so the workflow downloads the AppImage from this repo's GitHub release, not from argorobots.com: after uploading a release to the website, attach the AppImage to a GitHub release named after the version (`gh release create 2.0.27 --target 2.0.27 --title "2.0.27" --notes "Linux AppImage for the snap build." ArgoBooks-2.0.27-linux-x64.AppImage`), then trigger the workflow from the Actions tab or with `git tag snap-2.0.27 && git push origin snap-2.0.27`. It patches the version, URL and checksum itself, so the hardcoded ones in `snapcraft.yaml` are only a fallback for local builds. One-time setup: register the `argo-books` name on snapcraft.io (Ubuntu One account), then run `snapcraft export-login --export creds.txt` on any Linux machine (WSL works) and save the file's contents as the `SNAPCRAFT_STORE_CREDENTIALS` repository secret.

Screenshot URLs in the metainfo point at `argorobots.com/resources/images/store/`, which is kept in the website repository.
