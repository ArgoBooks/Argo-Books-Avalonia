# Marketing Video Tool

Makes the marketing videos from the real app. The app runs without a window, a script clicks, drags and types through it while every frame is saved, and the take is then cut into a finished video with a voiceover, captions, interface sounds and music. Each video comes out twice: 16:9 for YouTube and the website, and 9:16 for Shorts, Reels and TikTok.

The first video shows receipt scanning: a receipt photo dropped into the scanner, the result reviewed, and the expense saved with its receipt attached.

## Setup

- .NET 11 SDK and Python 3 with `numpy` and `Pillow`
- ffmpeg: `winget install Gyan.FFmpeg`
- A `.env` file beside this README (git ignores it) with the Azure Speech key for the voiceover:

```
AZURE_SPEECH_KEY=...
AZURE_SPEECH_REGION=eastus
```

## Commands

```
python make_video.py              records the take if there is none yet, then renders both videos
python make_video.py record       records the take again
python make_video.py render       renders both videos from the take already recorded
python make_video.py render wide  renders one video: wide or tall
```

The finished videos and their caption files (`.srt`, for uploading alongside) are in `work/videos/`. Everything the tool makes is kept in `work/`, which git ignores.

## What a recording touches

- It opens the sample company and shows it under the made-up name Cedar Ridge IT, with the sample company's banners hidden. Nothing is saved to it.
- Settings come from a fresh folder inside the build output, so your own settings, recent companies and window size are left alone.
- No usage statistics are sent, and no update check runs.
- The receipt is drawn by `make_receipt.py` and dated the day before the recording. The first scan of a receipt is a real one, made through the production server, and uses one of this computer's free monthly scans. Its result is kept in `work/scan-cache/`, so retakes replay it and cost nothing.

## Changing the video

- The script of the take is in `Takes.cs`. It leaves named marks as it goes (`click_scan`, `scan_done`, `saved`, ...).
- The edit is in `make_video.py`: `LINES` is the voiceover, and `EDIT` is the cut list, built from those marks, with the camera's zoom for each part and when each line starts. Voice lines are kept in `work/voice/`, so only a new or changed line goes to Azure.
- Each render prints the voice, music and sound levels and the finished loudness, and warns when a line runs into the next.

## The free accounting software roundup (YouTube video 13)

`roundup.py` makes the 6-minute comparison of Wave, Zoho Books, Argo Books and ZipBooks from Evan's own recording in the video's folder. Its takes, page captures and cards go to `work/roundup/`, and the video to `work/videos/`.

```
python roundup.py voice     cuts and cleans the recording only, and prints how it measures
python roundup.py           renders the video
python roundup.py shots 7 9 renders just those shots again, for checking
```

What it needs first, each made once:

- The takes: `welcome`, `tour` and `bank`, recorded with `dotnet bin/Release/net11.0/ArgoBooks.Video.dll <take> work/roundup/takes work/receipt.jpg work/scan-cache work/roundup/statement.csv`. The statement comes from `make_statement.py`. The receipt part reuses the receipt video's take.
- The pricing pages: `node capture_pages.js work/roundup/pages`, after `npm install` in this folder. It uses the Microsoft Edge already on the computer. Capture them again before a re-render, since prices change.
- The cards: `node render_cards.js <free-plan-limits.html> work/roundup/cards work/roundup/logos`, drawn from the comparison graphic's own HTML, with each product's icon from `work/roundup/logos/` (`wave.png`, `zoho.png`, `argo.png` and `zipbooks.svg`, taken from each product's own website).

The cut follows Azure's transcript of the recording. Whole sentences listed in `RETAKES` are dropped. Inside a sentence, the recording is split at its pauses (it was gated, so they are near silence), each part is transcribed on its own, and a part that the next one starts over is dropped as a false start; the cut prints every part it drops and every sentence it keeps in more than one part. Each shot, highlight and label then starts on the word it belongs to. The shot list is `shot_list()`.

## The QuickBooks migration (YouTube video 14)

`quickbooks_video.py` makes "How to Export Your QuickBooks Data and Switch to Free Software": a new company, the real QuickBooks import, and the app's Income Statement checked against the reports it read. Its files go to `work/qb/`, and the video to `work/videos/`.

```
python make_qb_exports.py work/qb/exports     writes the example reports, and prints their totals
python quickbooks_video.py voice              voices the script, or reads it from the cache, and measures it
python quickbooks_video.py frame 12 95        saves single frames to work/qb/check/
python quickbooks_video.py                    renders the video
```

The take is recorded with `dotnet bin/Release/net11.0/ArgoBooks.Video.dll quickbooks work/qb/takes work/receipt.jpg work/scan-cache work/qb/exports`. It imports five files through the production server, so each recording uses five of this computer's monthly spreadsheet imports. It prints what the company holds after each file, which must match the totals `make_qb_exports.py` printed. The numbers on the cards are typed into `shot_list()`, so a change to the example reports means recording again and updating them.

To test real exports, put them in a folder and run `dotnet bin/Release/net11.0/ArgoBooks.Video.dll qbcheck work/qb/check work/receipt.jpg work/scan-cache <folder>`. It imports every file through the QuickBooks screen and prints what the company holds after each one. The clips of QuickBooks itself are screen recordings from Intuit's public test drive, kept in `work/qb/clips/`.

## Free accounting software for Mac (YouTube video 15)

`mac_video.py` makes "Top 5 Free Accounting Software for Mac": Wave, Zoho Books, GnuCash, Manager and Argo Books, the catch in each, and Argo Books as it looks on a Mac. Its files go to `work/mac/`, and the video to `work/videos/`.

```
python mac_video.py voice              voices the script, or reads it from the cache, and measures it
python mac_video.py frame 12 95        saves single frames to work/mac/check/
python mac_video.py                    renders the video
```

On a Mac the app hides its own title bar and window buttons, leaves them to macOS, and shows Cmd where Windows shows Ctrl. The Mac takes are recorded from a copy of the released app with those macOS paths switched on, so the video shows what a Mac user downloads today:

1. `git worktree add --detach <folder> origin/main`, copy this tool into the copy's `tools/` folder, and add `Avalonia.Headless` and `Avalonia.Skia` to its `Directory.Packages.props` at the copy's Avalonia version.
2. In that copy only, make the `OperatingSystem.IsMacOS()` checks in `LanguageService.LocalizeShortcutModifier` and `MainWindow.ConfigureMacOsChrome` also pass when the environment variable `ARGO_VIDEO_MAC` is `1`. Never commit that change.
3. Build the tool there and record `welcome`, `tour`, `receipt` and `bank` with `ARGO_VIDEO_MAC=1` into `work/mac/takes`. The variable also makes the window 28 points shorter, the height of the title bar `mac_window.py` draws above each frame.

The pages are captured with `node capture_pages.js work/mac/pages wave_us zoho_mac zoho_us gnucash_home gnucash_download gnucash_features manager_download manager_home manager_cloud argo_downloads_mac argo_pricing`. Each is opened as a Mac's Safari, so download pages offer the Mac version. Intuit's pages refuse a headless browser, so the QuickBooks facts are on cards that name their source. The few lines the capture finds in the wrong place are placed by hand in `BOXES`, which needs checking after a fresh capture.

## Best QuickBooks Desktop alternatives (YouTube video 16)

`qb_desktop_video.py` makes "Best QuickBooks Desktop Alternatives (2026)": Sage 50, AccountEdge Pro, GnuCash, Manager and Argo Books, what each costs, whether your QuickBooks data comes with you, and the catch in each. Its files go to `work/qbvideo/`, and the video to `work/videos/`.

```
python qb_desktop_video.py voice              voices the script, or reads it from the cache, and measures it
python qb_desktop_video.py frame 12 95        saves single frames to work/qbvideo/check/
python qb_desktop_video.py                    renders the video
```

The takes are recorded from a copy of the released app, the same way as the Mac takes but without the Mac changes: `git worktree add --detach <folder> origin/main`, copy this tool's `Takes.cs` over the copy's, build it there, and record `welcome`, `tour`, `bill`, `salestax` and `quickbooks` into `work/qbvideo/takes`. The `quickbooks` take needs `work/qb/exports` as its last argument and uses five of this computer's monthly spreadsheet imports. The `bill` take turns one of the sample company's expenses into a bill, then opens the Accounts Payable Aging report.

The pages are captured with `node capture_pages.js work/qbvideo/pages accountedge_pricing accountedge_qb gnucash_download_win manager_download_win manager_cloud argo_downloads argo_pricing`. Sage's site refuses a headless browser and Intuit's refuses the connection, so their facts are on cards that name their source. GnuCash's features page is the one captured for video 15. The QuickBooks Online clip is video 14's, from `work/qb/clips`.

## How to do your own bookkeeping (YouTube video 17)

`bookkeeping_video.py` makes "How to Do Your Own Bookkeeping": a small business's routine in seven steps, from the first receipt to the reports at the end of the month, with the bank statement checked on the Bank Matching page. Its files go to `work/books/`, and the video to `work/videos/`.

```
python bookkeeping_video.py voice              voices the script, or reads it from the cache, and measures it
python bookkeeping_video.py frame 12 95        saves single frames to work/books/check/
python bookkeeping_video.py                    renders the video
```

The takes are recorded from a copy of the released app, as for video 16. `receipt` goes into `work/books/takes`. `payment`, `matching` and `reports` go there too, and each opens a copy of the company the `quickbooks` take saved, given as the last argument (`work/qbvideo/takes/Cedar Ridge IT.argo`). It is a real company rather than the sample, so a payment can be recorded and the reports carry its own name.

- `payment` records Priya Nair's overdue invoice as paid.
- `matching` writes October's statement from the company's own records, as a bank's website would give it, and gives the company January to September as already checked. It then imports October's statement on camera, ignores a transfer to savings, points at a fuel stop that was never recorded, and accepts a suggested match. Each recording uses one of this computer's monthly bank imports.
- `reports` shows the Income Statement for the year so far, then the Accounts Receivable Aging report.

`welcome`, `tour`, `bill` and `salestax` are video 16's.

## How much to set aside for taxes (YouTube video 18)

`taxes_video.py` makes "How Much to Set Aside for Taxes When You're Self-Employed": the 25 to 30 percent rule, the three things it covers, a worked example added up on screen, the free self-employed tax calculator on argorobots.com, and the habit of moving a share of every payment into its own account. Its files go to `work/taxes/`, and the video to `work/videos/`.

```
python taxes_video.py voice              voices the script, or reads it from the cache, and measures it
python taxes_video.py frame 12 95        saves single frames to work/taxes/check/
python taxes_video.py                    renders the video
```

The calculator is recorded with `node record_generator.js taxcalc work/taxes/takes`, at the app's window size so it sits beside the app's takes. It types the example's income and expenses for the US, then switches to Canada and Ontario. The figures on the cards are the calculator's for the 2026 tax year, so record again and update them when its rates change. The app's takes are video 16's `salestax` and video 17's `receipt` and `reports`.

## Small business tax deductions (YouTube video 19)

`deductions_video.py` makes "Small Business Tax Deductions: What You Can Actually Write Off": what a write-off really saves, the test a cost has to pass in the US and Canada, the small costs people miss, the 2026 mileage rates on the free mileage calculator, the home office, the mistakes to avoid, and keeping the proof. Its files go to `work/deductions/`, and the video to `work/videos/`.

```
python deductions_video.py voice              voices the script, or reads it from the cache, and measures it
python deductions_video.py frame 12 95        saves single frames to work/deductions/check/
python deductions_video.py                    renders the video
```

The calculator is recorded with `node record_generator.js mileage work/deductions/takes`. It types 4,000 US miles either side of the IRS's July 2026 rate change, then a 30 percent tax rate to show what the claim saves. The rates on the cards are the IRS's and the CRA's for 2026, so update them, and record again, when the rates change. The app's takes are video 17's `receipt` and `reports`.

## The local voice

`local_voice.py` narrates for free on this computer's NVIDIA GPU instead of Azure: Chatterbox (MIT) speaking in a 50/50 blend of Kokoro's `am_puck` and `am_fenrir` voices (Apache 2.0), with exaggeration 0.5, cfg weight 0.5 and seed 7. Each sentence is voiced on its own, transcribed by faster-whisper and compared with the script, and voiced again with another seed when a word is wrong, skipped or mumbled. Whisper's timings give every script word its time, for the cards and captions. Lines are kept in `work/voice-local/`, so only a new or changed line is voiced again.

It runs in its own venv, which git ignores. To build it:

```
uv venv --python 3.11 work/local-voice/venv
uv pip install --python work/local-voice/venv/Scripts/python.exe -r local_voice_requirements.txt --extra-index-url https://download.pytorch.org/whl/cu124 --index-strategy unsafe-best-match
```

`local_voice_requirements.txt` holds the versions it was built with. Without it, install `chatterbox-tts kokoro soundfile faster-whisper`, then `torch` and `torchaudio` 2.6.0 from the cu124 index, `setuptools<81` (newer ones leave Chatterbox without its watermarker) and `python -m spacy download en_core_web_sm`. The voice reference, `voice_ref_puck_fenrir.wav`, is made with Kokoro when it is missing.

A video uses it with `VOICE = "local"` at the top of its script: the T4 video and its three Shorts do. A Short passes its `LINES` to `short.voiced(LINES, voice_path, WORK, VOICE)`, and a long video passes `VOICE` to `mac.Voice`. Numbers, money and some initials are written out for the voice by `say()` (`$10,805.60` is read as "ten thousand eight hundred five dollars and sixty cents"), while the captions keep the script's own words; a word it still says wrong goes in `WORDS`. `python local_voice.py report` lists every sentence Whisper heard differently from the script, and `work/local-voice/venv/Scripts/python.exe local_voice.py try "A line"` voices a line to `work/local-voice/try_0.wav` to hear it.

## How to do T4 slips (YouTube video 23)

`t4_video.py` makes "How to Do T4 Slips for a Small Business (2026 Tax Year)": what a T4 is and who needs one, the boxes that matter worked out for one employee, what the employer pays on top, the deadline and the late penalties, the slips and the CRA's XML file made in Year end, sending the file through Internet File Transfer, the employees' copies, and the common mistakes. Its files go to `work/t4/`, and the video to `work/videos/`.

```
python t4_video.py voice              voices the script, or reads it from the cache, and measures it
python t4_video.py frame 12 95        saves single frames to work/t4/check/
python t4_video.py                    renders the video
```

The take is `yearend`, recorded from a copy of the released app, as for video 16, into `work/t4/takes`. It turns the sample company into a made-up café with one employee, Maya Torres, records her 26 pay runs for 2026, then opens Year end, types the payroll account number, looks along her slip's figures and the totals, and saves the slips (to `work/t4/takes/slips`) and the XML file (`T4-2026.xml`). It prints the slip's figures and keeps them in `yearend.json`, and the cards use them, so record again and update the cards when the rates change. Sources for every fact are in `t4_sources.txt`.

## The Shorts

- `catches_short.py` makes "the catch in each" from the recap of the roundup, in Evan's own voice. Run `roundup.py` first.
- `pc_short.py` makes "Free accounting software for PC", narrated by an ElevenLabs voice. The key is `ELEVENLABS_API_KEY` in `.env.local` beside this README, which git ignores. Speech made on the ElevenLabs free plan cannot be used commercially, so run `python pc_short.py revoice` on a paid plan before publishing.
- `bank_short.py` makes "Import a bank statement without linking your bank" from the `bank` take, narrated by the Azure voice.
- `spreadsheet_short.py` makes "Still keeping your books in a spreadsheet?" from the `tour` take, with the same voice.
- `mac_short.py` makes "Free accounting software for Mac" from the Mac takes and pages, with the same voice. Make those for `mac_video.py` first.
- `invoice_short.py` makes "Free invoice generator" from argorobots.com's free invoice generator, and `estimate_short.py` makes "Free estimate generator for contractors" from the estimate generator, both with the same voice. Record each take first with `node record_generator.js invoice work/invoice/takes` or `node record_generator.js estimate work/estimate/takes`: it opens the live page in Edge, types the document into it and downloads the PDF, saving every change with the hand's path, and the Short turns that into a take like the app's. The recording blocks the page's own statistics, so it does not count as a visit or a download.
- `qb_desktop_short.py` makes "QuickBooks Desktop alternatives" from the pages and takes of `qb_desktop_video.py`, with the same voice. Make those first. Sage's facts and the import's totals are drawn as cards, since Sage's site refuses a headless browser and the app's Income Statement is too small to read in a Short.
- `bank_matching_short.py` makes "The bookkeeping step most people skip" from the `matching` take of `bookkeeping_video.py`, with the same voice. Record that take first.
- `fading_receipt_short.py` makes "Your receipts are fading": the receipt photo in `work/` fading as thermal print does, how long the IRS and the CRA can ask for records, and the `receipt` take of `bookkeeping_video.py`, with the same voice.
- `bank_balance_short.py` makes "Your bank balance is lying to you": an example balance counting down as the sales tax, the unpaid bills and the income tax come off it, then the `salestax` and `bill` takes of `qb_desktop_video.py`, with the same voice.
- `pnl_short.py` makes "How to read a profit and loss statement": the example company's year so far as a waterfall of revenue, expenses and net profit, what one forgotten expense does to it, then the `receipt` take of `bookkeeping_video.py`, with the same voice. The figures are the ones the Income Statement in the `reports` take shows.
- `hourly_short.py` makes "Don't charge \$30 an hour": a full-time year's 2,080 hours shrinking as the weeks off and the unpaid admin come out, what the billable hours have to pay, and the two rates side by side, then argorobots.com's free hourly rate calculator, with the same voice. Record its take first with `node record_generator.js hourly work/hourly_short/takes`; the figures on the cards are the ones the calculator shows for that example. When Edge will not start, which happens while an update of it is waiting, the recorder uses Chrome.
- `margin_short.py` makes "Don't mark it up 50%": one \$40 sale drawn as a bar of cost and profit, its profit measured against the cost and then against the price, the bar growing to the \$80 price that keeps half, and the two over \$100,000 of sales, then argorobots.com's free markup and margin calculator, with the same voice. Record its take first with `node record_generator.js margin work/margin_short/takes`.
- `discount_short.py` makes "Giving 20% off?": one \$100 sale drawn as a bar of cost and profit, the discount coming off its profit end, and the sales it takes to make \$500 counted out at both prices, then argorobots.com's free break-even calculator, with the same voice. Record its take first with `node record_generator.js breakeven work/discount_short/takes`.
- `etsy_short.py` makes "Selling on Etsy for \$30?": the \$30 drawn as one bar that materials, shipping, Etsy's fees and an Offsite Ad each eat into while the amount kept counts down to \$8.20, then argorobots.com's free Etsy fee calculator, with the same voice. Record its take first with `node record_generator.js etsy work/etsy_short/takes`; the figures are a US shop's.
- `cake_short.py` makes "Selling a cake for \$50?": the cake drawn from above and cut into its materials and kitchen costs, the \$18.60 left shared over the three hours it took against \$25 an hour, and the \$106.40 it should cost, then argorobots.com's free cake pricing calculator, with the same voice. The figures are the calculator page's own worked example. Record its take first with `node record_generator.js cake work/cake_short/takes`.
- `freelance_tax_short.py` makes "Made \$60,000 freelancing?": the \$7,200 a 12% tax bracket suggests setting aside, drawn against the \$8,478 of self-employment tax and \$4,511 of income tax really owed, the \$5,789 gap and the four quarterly payments, then argorobots.com's free self-employed tax calculator, with the same voice. The figures are the calculator's federal 2026 estimate. Record its take first with `node record_generator.js freelancetax work/freelance_tax_short/takes`.
- `candle_short.py` makes "What does one candle really cost?", a quiz: three answers for one candle from a batch of 12, a bar that runs down while the viewer picks, then the right one, \$12.32, built up from \$5.52 of materials, \$5 of time and \$1.80 of fees, and what doubling the materials leaves, then argorobots.com's free candle pricing calculator, with the same voice. The figures are the calculator page's own worked example. Record its take first with `node record_generator.js candle work/candle_short/takes`.
- `craft_fair_short.py` makes "\$392 at a craft fair. Good day?": the day printed as a till receipt, the cash tin at the top and each cost printing below it until the \$69.80 left works out at \$7.76 an hour, then the same day with 24 sales, the 11 sales it takes to get the costs back, and argorobots.com's free craft fair calculator, with the same voice. The figures are the calculator page's own worked example. Record its take first with `node record_generator.js craftfair work/craft_fair_short/takes`.
- `late_fee_short.py` makes "Why clients pay you last": a client's 12 bills with money for 8, the ones with late fees sliding above the line and the viewer's invoice sinking below it, then what 60 days late costs the client with no late fee and with 1.5% a month (\$147.95, \$2.47 a day), the invoice moving back up the pile, and argorobots.com's free late fee calculator, with the same voice. Record its take first with `node record_generator.js latefee work/late_fee_short/takes`.
- `soap_short.py` makes "You sell a bar of soap for \$6. How much do you keep?", a quiz like the candle one: three answers, a bar that runs down while the viewer picks, then the \$6 drawn as a column that materials, time and selling costs eat down to \$0.27, and a double batch made in the same time bringing a bar to \$4.39, then argorobots.com's free soap pricing calculator, with the same voice. The figures are the calculator page's own worked example. Record its take first with `node record_generator.js soap work/soap_short/takes`.
- `tumbler_short.py` makes "You sell a tumbler for \$30. How much do you make?", a quiz like the soap one: three answers, a bar that runs down while the viewer picks, then the \$30 sale drawn as a column that materials, fees and time fill past the top for a \$5.90 loss, and a run of 10 from one design bringing a tumbler to \$24.90, then argorobots.com's free tumbler pricing calculator, with the same voice. The figures are the calculator page's own worked example. Record its take first with `node record_generator.js tumbler work/tumbler_short/takes`.
- `crochet_short.py` makes "You sell a crochet bear for \$25. What do you earn an hour?", a quiz like the tumbler one: three answers, a bar that runs down while the viewer picks, then the \$25 drawn as a column that Etsy's fees and the yarn eat into, what is left cut into five hours of \$3.23, a bar beside the US minimum wage, and a one-hour mini version that pays \$13.84 an hour, then argorobots.com's free craft pricing calculator, with the same voice. Record its take first with `node record_generator.js crochet work/crochet_short/takes`.
- `sticker_short.py` makes "You spend \$400 on a cutting machine. How many \$4 stickers until it's paid off?", a quiz like the crochet one: three answers, a bar that runs down while the viewer picks, then one \$4 sale drawn as a column that Etsy's fees, the postage and the sticker eat into, leaving \$1.82, a grid of 220 envelopes, and packs of five that pay the machine off in 39 orders, then argorobots.com's free break-even calculator, with the same voice. Record its take first with `node record_generator.js sticker work/sticker_short/takes`.
- `cleaner_short.py` makes "You charge \$40 an hour. What do you really earn?", a quiz for house cleaners like the sticker one: three answers, a bar that runs down while the viewer picks, then the \$40 hour as four bars worn down by the unpaid drive, gas and supplies, and taxes to \$18.75, a year of two houses a day that keeps \$36,000, and the \$53 rate that takes home \$50,000, then argorobots.com's free hourly rate calculator, with the same voice. Record its take first with `node record_generator.js cleaner work/cleaner_short/takes`.
- `driver_short.py` makes "You drive 20,000 miles a year and never log them. What does that cost you?", a quiz for delivery drivers like the cleaner one: three answers, a bar that runs down while the viewer picks, then each half of 2026 at its own IRS rate adding up to a \$14,850 deduction that saves \$3,712.50 at 25 percent, a claim with no log stamped denied, and a mileage log filling in as the fix, then argorobots.com's free mileage calculator, with the same voice. Record its take first with `node record_generator.js driver work/driver_short/takes`.
- `printable_short.py` makes "Someone buys your \$2 printable from an Etsy ad. How much do you keep?", a quiz for Etsy digital download sellers like the driver one: three answers, a bar that runs down while the viewer picks, then the \$2 drawn as a column that the listing renewal, the transaction fee, payment processing and the Offsite Ad eat down to \$1.06, the 45 cents every order pays set against a \$2, \$5 and \$10 sale, and a bundle of five files for \$8 that keeps \$5.59, then argorobots.com's free Etsy fee calculator, with the same voice. The figures are a US shop's. Record its take first with `node record_generator.js printable work/printable_short/takes`.
- `stylist_short.py` makes "You rent a chair and made \$40,000. How much self-employment tax do you owe?", a quiz for hairstylists like the printable one: three answers, a bar that runs down while the viewer picks, then the \$5,652 shown as the two 7.65% halves that a salon's payroll shares and a stylist renting a chair pays alone, and every \$100 from a client split into \$80 to keep and \$20 for tax paid in four quarterly payments, then argorobots.com's free self-employed tax calculator, with the same voice. The figures are the calculator's 2026 federal estimate. Record its take first with `node record_generator.js stylist work/stylist_short/takes`.
- `quilt_short.py` makes "Someone buys your \$400 quilt through an Etsy ad. How much does Etsy take?", a quiz for quilters like the printable one: three answers, a bar that runs down while the viewer picks, then the \$98.45 shown as the \$400 column the four fees eat into, the \$60 Offsite Ad fee set against every other fee together, and a \$480 price that keeps what a \$400 sale without an ad keeps, then argorobots.com's free Etsy fee calculator, with the same voice. Record its take first with `node record_generator.js quilt work/quilt_short/takes`.
- `t4_quiz_short.py` makes "Your T4 is 100 days late. What can the CRA charge?", a quiz for plumbers like the soap one: three answers, a bar that runs down while the viewer picks, then the flat \$100 for filing late beside the \$25 a day for the employee's copy counted up to \$2,500, the deadline moving to Monday, March 1, and the `yearend` take of `t4_video.py`, with the same voice. Record that take first.
- `t4_fast_short.py` makes "Your T4s are due soon. Here's the fast way to do them" from the `yearend` take, from the account number to the slips and the XML file, then where the file and the copies go, with the same voice.
- `t4_cost_short.py` makes "You pay your barista \$41,600. How much goes to the CRA?": Maya's deductions and the owner's own CPP and EI share added up to \$10,805.60, then the same totals in the `yearend` take, with the same voice. The figures come from `yearend.json`.
- `render_thumbnail.js` saves a thumbnail's HTML as a PNG: `node render_thumbnail.js thumbnail.html 1280 720`.

## Credits

The music and font need crediting. See `assets/CREDITS.txt`. The music's credit goes in the description of every video that uses it.
