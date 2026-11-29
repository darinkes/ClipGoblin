# Google verification (phase 6)

What ClipGoblin needs before real users can use the YouTube features: the
OAuth verification of its two sensitive scopes, and the YouTube API
Services audit. This file holds the text to paste into Google's forms, the
script for the demo video and a checklist of what must be true before
submitting.

Nothing here was submitted yet. Statements about Google's rules come from
the pages listed under [Sources](#sources), read on 29 November 2026; check
them again before submitting, they change.

## Two reviews, in this order

1. **OAuth app verification** (Google Cloud console, "Google Auth
   Platform"). Needed because both scopes are *sensitive*. Until it
   passes, users see "Google hasn't verified this app", at most 100 users
   can sign in, and in test mode sign-ins expire after 7 days. Neither
   YouTube scope is *restricted*, so no third-party security assessment
   (CASA) is needed. Takes a few business days once the branding is
   verified; the branding (app name, homepage, privacy policy, authorized
   domain, logo) is checked first.
2. **YouTube API Services audit** (the "YouTube API Services – Audit and
   Quota Extension" form). Needed because API projects that have not been
   audited can only upload private videos: YouTube makes every upload
   private, whatever the user chose. The same form raises the quota if the
   default of 10,000 units a day is not enough. It checks compliance with
   the YouTube API Services Developer Policies, so the gaps listed below
   matter for it even more than for the OAuth review.

The project must be switched from "Testing" to "In production" on the
consent screen page before the verification can be requested. That also
ends the 7-day expiry of test sign-ins; until the review passes, users get
the "unverified app" warning instead.

## Consent screen settings

| Field | Value |
|-------|-------|
| App name | ClipGoblin (exactly as in the app's title bar and on the homepage) |
| User support email | The maintainer's address (not written down here, the repository is public) |
| App logo | Optional. `assets/icon/clipgoblin-256.png` scaled to 120 × 120. A logo makes the brand review stricter and slower, so consider adding it only after the first verification |
| Application home page | https://darinkes.github.io/ClipGoblin/ |
| Privacy policy | https://darinkes.github.io/ClipGoblin/privacy.html |
| Terms of service | https://darinkes.github.io/ClipGoblin/terms.html |
| Authorized domains | darinkes.github.io (see the checklist: it must be verified in Search Console) |
| Developer contact | The maintainer's address |
| Client type | Desktop app; the redirect goes to `http://127.0.0.1:<port>/` (loopback with PKCE), so no redirect domain is needed |
| Scopes | `https://www.googleapis.com/auth/youtube.upload` and `https://www.googleapis.com/auth/youtube.readonly`, nothing else |

## Scope justifications

Ready to paste; each answers what the scope is used for, where the user
sees it, and why a narrower scope does not work.

### youtube.upload

> ClipGoblin is a free, open-source Windows desktop app for gamers who
> record with NVIDIA Instant Replay. It lets them cut a short clip from a
> recording and upload it to their own YouTube channel. ClipGoblin uses
> https://www.googleapis.com/auth/youtube.upload for exactly one API call:
> videos.insert with the resumable upload protocol. The upload only starts
> when the user clicks "Upload" in the "Upload to YouTube" dialog, after
> entering the title, description, tags and visibility (private, unlisted
> or public) that ClipGoblin sends unchanged. The upload runs in the
> background and resumes after a dropped connection. ClipGoblin keeps the
> returned video ID to show a link to the video and to mark the recording
> as uploaded.
>
> youtube.upload is the narrowest scope that allows videos.insert; the
> only other scopes that do (youtube, youtube.force-ssl) would also allow
> editing and deleting the user's videos, which ClipGoblin never does.

### youtube.readonly

> ClipGoblin uses https://www.googleapis.com/auth/youtube.readonly to
> read the list of videos on the signed-in user's own channel, so its
> library can show which recordings are on YouTube ("On YouTube" tag) and
> stays correct when the user changes the channel outside ClipGoblin:
>
> - a video the user deleted on YouTube no longer counts as uploaded, so
>   ClipGoblin does not claim the recording is online and does not warn
>   against uploading it again;
> - a recording the user uploaded another way (for example in YouTube
>   Studio) is recognised by its original file name and size, so it gets
>   the tag and ClipGoblin warns before uploading the same file twice.
>
> The calls are: channels.list (part=contentDetails, mine=true) to find
> the channel's uploads playlist, playlistItems.list (part=snippet,
> contentDetails) for the video IDs, titles and publishing dates, and
> videos.list (part=fileDetails) for the original file name and size of
> those videos. ClipGoblin checks at startup, when the user clicks Refresh
> or "Check now" (Settings > YouTube), and at most every ten minutes after
> the replay folder changes. The results are stored only on the user's
> PC; nothing is sent anywhere but to Google, and nothing on the channel
> is changed.
>
> No narrower option works. youtube.upload does not allow any of these
> read calls. An API key without OAuth only sees public videos and never
> fileDetails, but most clips are uploaded private or unlisted, and file
> details are only shown to the video's owner. Remembering only
> ClipGoblin's own uploads would miss videos deleted on YouTube and
> uploads made elsewhere, which is exactly what this feature is for. The
> scope is optional: users can untick it on the consent screen and still
> upload; ClipGoblin then only knows its own uploads and offers to sign in
> again.

## Demo video script

Google's requirements for the video: it shows the app that is submitted
(name and branding), the complete OAuth flow with the consent screen in
English showing exactly the requested scopes, and each scope in use.
Upload it to YouTube as **unlisted** and put the link into the form.
Reviewers usually also want to see the OAuth client ID in the browser's
address bar, matching the client being verified.

### Preparation

- `./tools/publish.ps1`, then `./tools/demo-video/start-demo.ps1`. It
  builds a demo library of hard links to four recordings (real game
  names, the originals stay untouched) and a fresh data folder with the
  English UI, starts ClipGoblin on them with `CLIPGOBLIN_LOG` on, and
  starts the caption bar (`tools/demo-video/caption-bar.ps1`: always on
  top at the bottom; left click next caption, right click back, middle
  click close; it never takes the focus).
- The maintainer's real channel is fine: until the audit, every upload is
  private anyway, and only the demo's own videos are uploaded and deleted.
- At least one hour before recording, upload one demo recording in
  YouTube Studio (private, from the demo library folder so name and size
  match); shot 10 deletes it. ClipGoblin doesn't count an upload as gone
  within its first hour, because YouTube can take a while to list it.
- Right before recording: remove ClipGoblin at
  myaccount.google.com/permissions (so the consent screen shows both
  scopes; the normal ClipGoblin loses its sign-in), turn on Windows
  "Do not disturb", close Discord and private tabs, and open the
  homepage and YouTube Studio in the browser.
- Record with the Windows Snipping Tool (Win+Shift+R, whole screen); it
  can pause, e.g. while YouTube processes an upload.

### Lessons from the first attempt (29 November 2026)

Two shots failed; the causes are not known yet. Next time
`CLIPGOBLIN_LOG` is on (start-demo.ps1 sets it) and shows what the
channel check gets from YouTube and why each recording keeps or loses
its tag. Read it before changing anything.

- Shot 10: the preparation clip, uploaded in YouTube Studio about an
  hour earlier and deleted there with "Delete forever" (the watch page
  then said "removed by the uploader"), kept its "On YouTube" tag after
  "Check now". Unknown: whether YouTube still listed the video, whether
  the check ran, or whether the one-hour grace period held it back
  (ClipGoblin takes the upload time from YouTube's publish date).
- Shot 9: the Battlefield V recording uploaded in YouTube Studio was not
  recognised by "Check now". Unknown: whether YouTube had the file name
  yet, or whether the check ran.
- Settings went on saying "Signed in" after Google had ended the
  sign-in (access removed on Google's page before recording); fixed in
  0222c2b. "Sign out" then seemed to do nothing; not yet explained.
- To zoom on `client_id=` in shot 4: Windows Magnifier (Win+Plus, Win+Esc).

### Shots

| # | Show | Caption / narration |
|---|------|---------------------|
| 1 | The homepage https://darinkes.github.io/ClipGoblin/, scroll to "Your clips, your channel", click the privacy policy link | "ClipGoblin is a free, open-source desktop app for NVIDIA Instant Replay recordings. This is its homepage and privacy policy." |
| 2 | Start ClipGoblin; the library with the sample recordings, the window title "ClipGoblin" and the icon | "The app is called ClipGoblin. The library shows the user's recordings." |
| 3 | Settings > YouTube: "Not signed in"; click **Sign in** | "Signing in to YouTube is optional and starts here." |
| 4 | The browser opens Google's sign-in. Zoom in on the address bar until `client_id=…` is readable, hold for three seconds. Pick the account | "The sign-in uses ClipGoblin's OAuth client, ID shown in the address bar." |
| 5 | While the app is unverified: the warning, "Advanced", "Go to ClipGoblin (unsafe)" | (No caption needed; skip once verified.) |
| 6 | The consent screen: app name ClipGoblin and both permissions, "Manage your YouTube videos" (youtube.upload) and "View your YouTube account" (youtube.readonly), both ticked. Show the "English" language selector at the bottom left. Click **Continue** | "ClipGoblin asks for two permissions: uploading videos, and viewing the videos on the user's channel." |
| 7 | The browser tab says "Signed in to YouTube"; back in the app: "Signed in to YouTube", the CHANNEL section with "Channel checked at …: N videos" | "Back in the app, ClipGoblin is signed in and has read the list of videos on the channel." |
| 8 | **youtube.upload:** in the library, right-click a recording > Upload to YouTube. Enter a title, a description and a tag, choose **Private**, click **Upload**. Show the progress under Uploads until it is done, click the link: the video with the same title opens on YouTube | "youtube.upload is used for one thing: uploading the clip the user picked, with the details the user entered." |
| 9 | **youtube.readonly, uploads made elsewhere:** in YouTube Studio, upload one of the demo recordings (from the demo library folder, so name and size match); pause until it is processed. Back in ClipGoblin, Settings > YouTube > **Check now**; the status shows one video more. In the library, filter by the "On YouTube" tag: that recording now has it | "youtube.readonly lets ClipGoblin see the videos on the user's channel. A recording uploaded in YouTube Studio is recognised by its original file name and size." |
| 10 | **youtube.readonly, deleted videos:** in YouTube Studio, delete the video uploaded during preparation. In ClipGoblin, **Check now**; that recording loses the "On YouTube" tag | "When the user deletes a video on YouTube, ClipGoblin no longer marks the recording as uploaded. ClipGoblin only reads; it never changes anything on the channel." |
| 11 | Settings > YouTube > **Sign out**: "Not signed in". Open myaccount.google.com/permissions (security.google.com/settings/security/permissions): ClipGoblin is no longer listed | "Signing out deletes the sign-in from the PC and revokes ClipGoblin's access at Google. Users can also remove the access on this page." |
| 12 | The library after sign-out: no "On YouTube" tags, the finished upload is gone from the Uploads list | "Signing out also deletes everything ClipGoblin got from YouTube." |

Optional, if the video stays short: sign in again, untick "View your
YouTube account" and show that uploading still works and Settings offers
"Sign in again". It proves the read scope is optional.

## Checklist

✅ done, ❌ missing, ❓ to check in the Cloud console.

### Consent screen and project

- ❓ App name "ClipGoblin" matches the app and the homepage.
- ❓ Only the two scopes are configured; no leftover scopes.
- ❓ darinkes.github.io is verified in Google Search Console by an owner
  or editor of the Cloud project. github.io is a public suffix, so
  darinkes.github.io counts as its own domain and has to be verified at
  its root. The project page lives under /ClipGoblin/; verifying
  `https://darinkes.github.io/` needs a file or meta tag at the root,
  which needs a user site repository `darinkes/darinkes.github.io` (it
  does not exist yet). If Google does not accept that, a custom domain is
  the fallback.
- ❓ Publishing status switched to "In production".
- ❓ Support and developer emails are monitored; Google replies there.

### Homepage (docs/index.html)

- ✅ On the authorized domain, public, not just a login page.
- ✅ Says what the app does and who makes it.
- ✅ Links the privacy policy (same URL as on the consent screen) and the
  terms.
- ✅ Links the YouTube Terms of Service.
- ✅ "Your clips, your channel" fixed on this branch: it said ClipGoblin
  asks for "one permission only" and "does not read … anything else on
  your YouTube channel", which stopped being true with youtube.readonly.
  Reviewers compare the homepage with the requested scopes.

### Privacy policy (docs/privacy.html)

- ✅ Same domain as the homepage, linked from it.
- ✅ Says the app uses YouTube API Services, links the Google Privacy
  Policy and the YouTube Terms of Service.
- ✅ Names both scopes, what is read, what is stored where, who receives
  it, no selling or ads.
- ✅ Limited Use statement for the Google API Services User Data Policy.
- ✅ Revoking access, with the link to Google's permissions page.
- ✅ Contact for privacy questions (GitHub issues).
- ✅ Data stored on the device is described (no cookies).
- ✅ Retention matches the app: data from YouTube is deleted on sign-out
  and when Google rejects the sign-in, unconfirmed uploads after 30 days.
- ✅ Names every trigger of the channel check, Refresh and "Check now"
  included.

### The app

- ✅ Uploads only start from the user's click, with the user's title,
  description, tags and visibility; nothing is added to them; titles up
  to YouTube's limit of 100 characters.
- ✅ Visibility is chosen in the upload dialog ("Who can watch it").
- ✅ Signing out revokes the token at Google and deletes it locally;
  tokens are encrypted with Windows DPAPI.
- ✅ Data from YouTube is deleted when the sign-in ends. See "Closed
  gaps" below.
- ✅ The YouTube Terms of Service and the privacy policy are linked under
  every sign-in button. See "Closed gaps" below.
- ✅ The upload dialog says "Sign in to YouTube" like Settings. "Sign in
  with Google" is the wording of Google's branded button, which comes
  with its own design rules.

## Closed gaps

Found while preparing this document; both would have failed the YouTube
audit.

### 1. Delete YouTube data when access ends

The YouTube API Services Developer Policies (III.D.2.3, III.E.4) require:

- after the user revokes access in the app, revoke the token right away
  (done) and delete the user's API data within 7 days;
- after access was revoked on Google's page, delete it within 30 days,
  and periodically check that the tokens still work;
- stored API data other than the tokens may be kept for at most 30 days
  unless it is refreshed.

The upload history kept video IDs, titles and the original file names
read from the channel forever, also after sign-out. Now:

- `YouTubeAuthenticator.SignedOut` fires on sign-out and when Google
  rejects the refresh token (`invalid_grant`, e.g. after the user removed
  the access on Google's page). `UploadHistory.Forget` then deletes the
  history and the finished jobs of the upload list (they hold the video
  IDs too); queued, running and failed uploads stay. Starting signed out
  does the same, which cleans up after older versions.
- The "On YouTube" tags disappear with it. After the next sign-in, the
  forced channel check brings them back for everything still on the
  channel (with youtube.readonly).
- Every successful channel check marks the whole history as confirmed
  (`uploads.refreshed_at`). At startup, uploads unconfirmed for 30 days
  are dropped, with finished jobs that old. That mostly affects users who
  unticked the read permission.
- The privacy policy's "Storage and deletion" section says so.

Not covered: a ClipGoblin that is never started again keeps its data
until the user deletes the data folder; the uninstaller leaves the data
folder alone on purpose. The privacy policy explains how to delete it.

### 2. Terms and privacy links in the app

The Developer Policies (III.A.1, III.A.2) require the API client itself to
show a link to the YouTube Terms of Service and a privacy policy that
users agree to before using it. A note under the sign-in buttons in
Settings > YouTube and in the upload dialog now says "Signing in means
you agree to the YouTube Terms of Service. ClipGoblin's privacy policy
explains what it does with your YouTube data." with both links, opened in
the browser.

## Notes for the YouTube audit form

The form asks for much of the above again; reuse the scope texts and the
demo video. Points worth stating:

- What it is: a desktop app; every API call runs on the user's PC with
  the user's own OAuth token. There is no server and no data reaches the
  developer.
- API calls and quota: videos.insert per upload; channels.list,
  playlistItems.list and videos.list for the channel check, one unit per
  50 videos, at most every ten minutes per running app (more often only
  when the user asks). Estimate users × uploads per day for the quota.
- Uploads are never automatic, metadata is the user's, visibility is the
  user's choice.
- How data is deleted: sign-out or an expired sign-in, the 30-day rule
  for unconfirmed uploads, uninstall plus
  deleting `%LOCALAPPDATA%\ClipGoblin`, and Google's permissions page.
- The repository is public, so the reviewer can read the code:
  `src/ClipGoblin.Core/YouTube/`.

## Sources

- [Sensitive scope verification](https://developers.google.com/identity/protocols/oauth2/production-readiness/sensitive-scope-verification)
- [Verification requirements](https://support.google.com/cloud/answer/13464321)
- [Demo video](https://support.google.com/cloud/answer/13804565)
- [Brand verification](https://developers.google.com/identity/protocols/oauth2/production-readiness/brand-verification)
- [YouTube API Services Developer Policies](https://developers.google.com/youtube/terms/developer-policies)
- [Complying with YouTube's Developer Policies](https://developers.google.com/youtube/terms/developer-policies-guide)
