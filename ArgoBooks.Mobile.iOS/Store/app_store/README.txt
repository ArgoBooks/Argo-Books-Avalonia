ARGO BOOKS FOR IPHONE: APP STORE CONNECT

What the App Store needs before the first iPhone build can go to TestFlight and then out to everyone, in the order to
do it. The build, the signing and the upload all happen on GitHub (docs/Mobile-release.md); these steps are the ones
only you can do, at developer.apple.com and appstoreconnect.apple.com, signed in as the account that owns team
UNY588XCCT (the same one the games use).


1. REGISTER THE APP GROUP (developer.apple.com, once)

The app, its widgets and its share screen pass files and the widget summary to each other through an App Group.
Apple's API cannot make one, so it is done by hand:

1. Go to Certificates, Identifiers & Profiles, then Identifiers.
2. Choose the + button, pick App Groups, Continue.
3. Description: Argo Books. Identifier: group.com.argorobots.argobooks. Continue, then Register.


2. REGISTER THE THREE APP IDS (developer.apple.com, once)

Still under Identifiers, choose + then App IDs, then App, for each of these. Use Explicit for the bundle ID.

  Description            Bundle ID                           Capabilities to tick
  Argo Books             com.argorobots.argobooks            App Groups, Associated Domains
  Argo Books Widgets     com.argorobots.argobooks.widgets    App Groups
  Argo Books Share       com.argorobots.argobooks.share      App Groups

After registering each one, open it, choose Configure (or Edit) next to App Groups, tick
group.com.argorobots.argobooks and save. Apple may warn that existing profiles become invalid; that is fine, the
release run makes new ones.

The release run would register the three ids by itself, but it cannot add them to the group, so doing both here at
once saves a failed run.


3. CREATE THE APP RECORD (appstoreconnect.apple.com, once)

Apps, then the + button, then New App:
  Platforms: iOS
  Name: Argo Books Accounting (listing.txt; the name must be unique on the App Store)
  Primary language: English (Canada), or English (U.S.) to match the desktop listing
  Bundle ID: com.argorobots.argobooks
  SKU: argobooks-ios
  User access: Full Access

The release run stops with "No app in App Store Connect" until this exists.


4. FILL IN THE APP'S PAGES (App Store Connect, before the first review)

- App Information: name, subtitle, categories, content rights and age rating, from listing.txt and
  app_privacy_answers.txt.
- App Privacy: the privacy policy link and the data types, from app_privacy_answers.txt.
- Pricing and Availability: Free, from app_privacy_answers.txt.
- The version page (1.0 Prepare for Submission): promotional text, description, keywords, support URL, copyright,
  screenshots and the App Review notes for the sample books, from listing.txt and app_privacy_answers.txt.


5. SWITCH ON THE UPLOAD (GitHub, once)

The signing secrets are already set: IOS_DIST_P12, IOS_DIST_P12_PASSWORD and the APPLE_API_* and APPLE_TEAM_ID ones
the games use. On GitHub open the repository, then Settings, Secrets and variables, Actions, Variables, choose New
repository variable, name it IOS_UPLOAD and set it to true. From the next mobile-v tag on, the iPhone build goes to
TestFlight by itself. Delete the variable to stop the uploads.


6. TEST IT IN TESTFLIGHT

1. Push a mobile-v tag (docs/Mobile-release.md). About half an hour after the run ends, the build shows under
   TestFlight in App Store Connect.
2. The first time, answer the export compliance question (app_privacy_answers.txt, section 4).
3. Under Internal Testing, make a group, add yourself, and turn on the build for it. Install TestFlight from the App
   Store on the iPhone and open the invite.
4. Check on the phone: pairing by QR code, scanning a receipt, sharing a photo from Photos into Argo Books, both Home
   Screen widgets, the quick actions on the app icon, the Scan receipt button in Control Center (iOS 18 and later),
   a link such as https://argorobots.com/app/capture/scan opening the app, and items saved offline sending later.


7. SUBMIT FOR REVIEW

On the version page choose Add for Review, pick the TestFlight build, and send it. Apple usually answers within a
day or two. Choose "Manually release this version" if you want to pick the day it goes out.


8. THE WEBSITE FILE FOR LINKS

For https://argorobots.com/app/... links to open the app, the website must serve
https://argorobots.com/.well-known/apple-app-site-association (and the same on www.argorobots.com) as JSON, with
no redirect and no file extension:

{"applinks":{"details":[{"appIDs":["UNY588XCCT.com.argorobots.argobooks"],"components":[{"/":"/app/*","comment":"Opens Argo Books on the phone at the matching screen."}]}]}}

Apple's servers fetch it when the app is installed, so it must be live before testers install the build.


PICTURES

icon_1024.png   1024x1024, 24-bit PNG, no transparency. The app icon, also built into the app. Apple rounds the
                corners itself.

SCREENSHOTS (still to do: iphone_6_9_inch_screenshots/, 10 of 10)
Fill all ten. They need the app on a 6.9-inch iPhone (16 Pro Max, 17 Pro Max or later) with a company paired; a
TestFlight build works, since iOS allows screenshots. Apple scales them down for the smaller iPhones, and no iPad
ones are needed because the app is iPhone only.
Suggested order: 01 the receipt scanner, 02 AI receipt reading filling in a receipt, 03 the home screen with what is
owed, 04 a new invoice, 05 recording a payment, 06 transactions with a receipt picture, 07 a report such as cash
flow, 08 the Home Screen widgets, 09 the share sheet bringing in a PDF, 10 app lock with Face ID.
Meets: 1 to 10 screenshots, PNG or JPEG, 1320x2868 or 1290x2796 portrait (or the same turned sideways).

NOT MADE HERE
- An app preview video, optional, up to three, 15 to 30 seconds each.


ALSO IN THIS FOLDER

- listing.txt: the listing's text (name, subtitle, description, keywords and the rest).
- app_privacy_answers.txt: the answers for App Privacy, App Review, export compliance, age rating and pricing.
