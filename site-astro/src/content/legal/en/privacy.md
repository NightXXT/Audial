---
titulo: "Privacy policy"
descricao: "How Audial handles your data: what it accesses, where it stores it and which services it talks to."
atualizada: "Updated November 29, 2026"
notaIdioma: "This is a translation of the [Portuguese version](/privacidade), provided for convenience. If the two differ, the Portuguese version prevails."
---

Audial is a free Windows app that plays music from YouTube Music and music files from your own PC. It doesn't require an Audial account, shows no ads and uses no tracking or analytics tools. Audial **has no server or database of its own**: what the app saves stays on your computer, and what it sends goes straight to the services listed below, only when you use the feature. This page explains what the app accesses, where it stores it and which services it talks to.

## Signing in with Google

If you choose to sign in with your Google account, Audial only asks for the **youtube.readonly** permission, which lets it read, without changing anything:

- your playlists and their items;
- your liked videos and songs;
- your channel identifier, used to find the liked list;
- public video details, such as title and length.

This data is only used to show your library inside the app. Audial doesn't create, edit or delete anything in your account, doesn't send this data to third parties and doesn't use it for advertising.

The access tokens are stored **only on your computer**, in the `%LOCALAPPDATA%\YtMusicDesktop` folder, encrypted by Windows itself (DPAPI), so that only your Windows user account can read them.

You can sign out at any time in Settings. When you delete the session, Audial revokes its access with Google. You can also revoke it at [myaccount.google.com/permissions](https://myaccount.google.com/permissions).

Audial's use of information received from Google APIs adheres to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements.

## Music on your PC

You can choose folders on your computer so Audial plays the music files in them (mp3, flac, m4a, ogg and wav). The files never leave your PC:

- Audial only reads the files, without changing anything in them, and plays them straight from the disk;
- the file, cover, album and folder path are not sent to any service. Search, covers and recommendations for this music happen on the PC itself;
- on Discord, the live stream overlay and the lyrics lookup, if used, only the song's title and artist are sent (and, for lyrics, the length);
- this music isn't sent to Listen together rooms, because the other computers don't have the file: while one of these songs plays, the room says so and waits for the next one.

Audial keeps on your computer the list of chosen folders, the information read from the files and the covers taken from them, so the list opens faster. Removing a folder in “PC music” deletes that list and those covers, and your files stay where they were.

## Data stored on your computer

- App preferences (volume, appearance, equalizer, integrations turned on).
- Recent history of what you listened to, used on the Home screen.
- The folders chosen in “PC music”, the information read from the files and the covers taken from them.
- The sign-in tokens, encrypted as described above.
- The hearing test result, if you take it: it's done and stored on the PC only.
- If you tried the closed beta: the old invite code and the last license, which are no longer used for anything.

Uninstalling the app and deleting the `%LOCALAPPDATA%\YtMusicDesktop` folder removes everything.

## Services the app talks to

- **YouTube and YouTube Music:** search, recommendations, covers and the audio itself come straight from them to your PC, subject to [Google's privacy policy](https://policies.google.com/privacy).
- **Lyrics** (when you open a song's lyrics): the song's title, artist and length are sent to [LRCLIB](https://lrclib.net), a public lyrics collection, to find the synced lyrics.
- **Headphone correction** (only when you pick a model): Audial downloads that model's correction curve from GitHub, from the public AutoEq project. The request only reveals the name of the chosen model.
- **Discord** (optional, can be turned off in Settings): the Discord app open on your PC receives the song, artist and cover you're listening to (for a song from your PC, only the title and artist), and Discord shows it on your profile. When you create a Listen together room, the status also shows how many people are in it and the “Join” button, with the room code, to anyone who sees your profile. People who come through it ask to join and only get in if you accept.
- **Listen together** (only when you create or join a room): the invite and the start of the connection go through [ntfy.sh](https://ntfy.sh), encrypted. STUN servers from Cloudflare and Google help find the address for the direct connection. After that, the computers talk directly, encrypted, and exchange the name shown in the room, the song and the position. Music from your PC isn't sent to the room. People in the room can see your IP address.
- **Live stream overlay** (optional, off by default): while it's on, the current song (title, artist and cover; for a song from your PC, only the title and artist) is published to a random ntfy.sh channel, which anyone with the overlay link can see. In Settings, “Make a new link” changes the channel, and the old link stops working.
- **Control from your phone** (only when you link it): uses YouTube's TV-code pairing service.
- **GitHub:** the app checks the project's releases page on GitHub to know if there's a new version and downloads the update from there. It only installs an update carrying the project's digital signature.

People who tried the closed beta may have a version that still tries to check the old invite at `audial.com.br`. That address no longer has a server: the request isn't answered or stored by Audial, and the app keeps working normally.

## This website

The site is static and hosted by GitHub Pages, which logs technical access data, such as IP address and browser, under [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement). The download button leads to the installer in the project's releases on GitHub. To show the installer's version, size and checksum, the home page and the download page query GitHub's public API, with no login and no cookie. The fonts come from Google Fonts. The support page shows a Pix key and a link to Ko-fi: Pix happens in your bank's app and the coffee is paid on the Ko-fi website, under its policy; this site doesn't receive or store payment data. The `/juntar` page, opened by Discord's “Join” button, reads the room code from its own address and only hands it to the Audial on your PC. The `/overlay` page shows the song your Audial publishes on ntfy.sh. The site stores in your browser, only during the visit, a note that the splash screen has already been shown. The site uses no cookies, visit counters or analytics tools.

## Why we use each piece of data

Brazil's General Data Protection Law (LGPD) requires a legal basis for each use. In Audial, everything that leaves your PC happens **by your choice** (consent, art. 7, I) or to do what you asked for (art. 7, V): signing in with Google, the lyrics lookup, headphone correction, Discord status, Listen together, the live stream overlay and control from your phone. Each one only happens when you use it, and you can turn it off whenever you want, without losing the rest of Audial.

## How long we keep it

Audial doesn't keep your data outside your computer. On your PC, everything stays until you delete it (see “Data stored on your computer”). Outside services follow their own retention periods: ntfy.sh, for example, keeps Listen together and overlay messages for up to 12 hours.

## Data outside Brazil

Many of the services Audial uses are outside Brazil, such as in the United States: GitHub, which hosts the site and the updates, Google, Discord, ntfy.sh, Cloudflare, LRCLIB and Ko-fi. Data only goes to these services to do what this page describes, because you chose to use the feature, and each one follows its own privacy and security policy (LGPD art. 33).

## Security and incidents

Connections are encrypted, your sign-in is encrypted on your PC and the app only installs updates carrying the project's digital signature. No system is flawless: if a security incident happens that may put you at risk, the affected people and Brazil's National Data Protection Authority (ANPD) will be notified, as the LGPD requires (art. 48).

## Minimum age

Audial is for people **13 or older**, the same minimum age as YouTube. People between 13 and 17 need permission from a parent or guardian to use Audial.

## Your rights

Under the LGPD (art. 18), you can, at any time:

- confirm whether we process your data and ask for a copy of it;
- correct wrong or outdated data;
- ask for unnecessary data to be deleted, blocked or anonymized;
- take your data to another service (portability);
- know which services your data is shared with;
- withdraw consent and ask for the data tied to it to be deleted;
- file a complaint with the [ANPD](https://www.gov.br/anpd).

Since Audial doesn't keep anything of yours on a server, you can do almost everything yourself inside the app: in Settings you can sign out of your Google account, turn off Discord and the overlay, change the overlay link and remove folders from PC music. For anything else, contact the person responsible for Audial through the **contact channel**: a direct message to Audial's creator on the [Discord server](https://discord.gg/v6RtzaeP7). Don't use a GitHub issue for requests about your data, because it's public. Requests are answered within 15 days. Requests in English are welcome.

## Who looks after your data

The party responsible for processing the data (the controller, under the LGPD) is **NightX**, Audial's creator, an individual who develops the project independently, in Brazil. NightX also handles data requests, through the contact channel above. If an authority needs it, the full identification of the person responsible will be provided to it.

## Changes

If this policy changes, the date at the top will be updated and the changes are recorded in the [project's repository](https://github.com/NightXXT/Audial). General questions that don't involve your data can also go through an [issue on GitHub](https://github.com/NightXXT/Audial/issues).
