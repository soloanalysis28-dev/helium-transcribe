# Helium Transcribe — age rating answers + screenshot checklist

## Age rating questionnaire (IARC, in Partner Center) — draft answers
Answer honestly; expected result: **Everyone / 3+** (utility, no content).

- Violence / fear / horror: **No** (the app contains no such content)
- Sexual content / nudity: **No**
- Language / profanity in the app itself: **No**
  (users transcribe their own recordings; the app ships no profanity)
- Drugs, alcohol, tobacco references: **No**
- Gambling (real or simulated): **No**
- User-generated content shared between users: **No**
  (transcripts stay on the user's machine; nothing is shared in-app)
- Users can communicate / interact with each other: **No**
- Shares user location: **No**
- Digital purchases: **No** for the free beta
  (revisit if/when Pro is sold through the Store)
- Unrestricted internet access: **No**
  (only the one-time model download; no browsing)

## Screenshot checklist (capture on Halo's machine, Alpha 10)
Store minimum: 1 screenshot, 1366×768 or larger (PNG). Aim for 4–5,
dark and light mixed, real transcript text (no lorem ipsum):

1. [ ] Main Transcribe view mid-job — sections appending, progress bar,
       model trio (shoe/scales/globe) + Private by design card visible
2. [ ] Finished transcript with timestamps + EXPORT grid expanded
3. [ ] Edit tab — section playing, loop/speed controls visible
4. [ ] Names page with a few example names filled in
5. [ ] Settings — logo A/D picker + theme, "Updates via Microsoft Store"
       (Store build) or Updates panel (normal build)
- Window maximised or clean 1366×768+ crop; no personal file names visible
- Optional: 300×300 Store logo is already generated (packaging/Assets)

## Submission checklist — Halo's steps
1. [ ] storedeveloper.microsoft.com → Get started for free → Individual
       (ID + selfie). Start there, not Partner Center directly, so
       registration is free.
2. [ ] Partner Center → Apps and games → New product → MSIX or PWA app →
       reserve name **Helium Transcribe** (check availability first).
3. [ ] Open the product → Product management → Product identity → copy
       the three identity values and send them to Muse (screenshot is fine).
4. [ ] Muse drops the values into packaging/AppxManifest.xml, CI builds
       the final unsigned .msix, Muse verifies it.
5. [ ] Host privacy-policy.html on the Helium site; note the URL.
6. [ ] Start submission: Packages = upload .msix; Store listings =
       paste listing-description.md; upload screenshots; Privacy policy
       URL; Age ratings = answers above; Pricing = Free.
7. [ ] Beta access: use **package flights** (Product management →
       Package flights) with tester Microsoft-account emails, or set the
       listing discoverability to hidden/private until public launch.
8. [ ] Submit → certification (up to ~3 business days) → fix anything
       flagged, resubmit. Microsoft signs the package; testers install
       from the Store with no SmartScreen warning.
