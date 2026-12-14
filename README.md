# GDD Studio

A Windows desktop app to write, organise and share game design documents.

- **Pipeline guide** — the seven production stages (Concept, Pre-production, Production, Alpha, Beta, Release,
  Post-launch) with their goals, exit gates and required documents, a live per-project checklist, and the next step
  to take (the first document not approved yet) one click away.
- **Project fact sheet** — title, tagline, high concept, genre, setting, camera, player modes, player fantasy, core
  loop, pillars, USPs, comparables, audience, age rating, platforms, business model, price, languages, engine, release
  target, team and budget. Genres, platforms, ratings, languages and the other lists are tag fields with
  industry-standard suggestions (type to filter, Enter to add, free text allowed).
- **22 templates** — one-pager, pitch, market analysis, GDD, art bible, TDD, narrative bible, production plan,
  prototype report, feature spec, level design, character sheet, UI/UX spec, audio, economy, QA plan, playtest report,
  certification checklist, localisation kit, launch plan, LiveOps roadmap, post-mortem (+ blank).
- **Guided forms** — each template asks its questions, pre-filled from the fact sheet; answers become the first
  draft and new answers can go back into the fact sheet for the next templates. Unanswered sections keep their guidance
  as grey placeholder text.
- **Examples and tips everywhere** — every template section and fact sheet field shows what to write, a concrete example
  and a tip. All examples describe the same imaginary game, *Lanternwood*, so a beginner sees one coherent set of
  documents from one-pager to post-mortem.
- **Guide** — a beginner's guide in the app: what design documents are and who reads them, how to write good ones,
  the production stages and their documents, the fact sheet field by field, pictures, review and approval, and a
  glossary of game development terms.
- **Writing help** — a side panel in the editor shows the example and tip of the section under the caret, and what the
  document is for. The editor counts the sections still to write and jumps to the next one (F11); typing in a
  placeholder replaces it. Documents save themselves; approving one with unwritten sections asks first.
- **Pictures, moodboards, videos and files** — insert pictures, paste a screenshot (Ctrl+V), drag files onto the page,
  or attach any file (videos, sounds, 3D models, PDFs…). Several pictures at once make a moodboard (a captioned grid).
  Every file is kept as it is, at full quality, in the library folder — `Pictures`, `Videos`, `Audio`, `Models` or
  `Files`, then a folder per project — and documents store only its relative path. Right-click to resize, view full
  size, open, save a copy, show in folder or remove; double-click to view a picture full size or open a file. Pictures
  from earlier versions move out of their documents into the folder, losslessly, when the document is opened. In the
  browser view pictures open at full size and videos and sounds play; an HTML export copies the files beside the page.
- **Built-in word processor** — headings, fonts, colours, highlight, lists, indentation, alignment, tables, pictures,
  spell check, undo/redo. Export to RTF (opens in Word), HTML, or print / PDF.
- **Light or dark** — *Settings › Theme*: same as Windows (default, follows it live), light or dark. In dark the
  document page is dark too; files, prints and the shared library keep their white-paper colours.
- **One central library** — every project and document lives in one SQLite database with stage, status
  (Draft / In review / Approved / Obsolete), author, search and filters.
- **Team writing** — the computer holding the library shares it on the local network. Teammates paste its invitation
  in their GDD Studio (*Team* page) and read and write in the same library; each sees the others' changes within
  seconds. A document open in one app is read-only in the others (who are editing it shows in the lists) and follows
  the changes as they are saved. Projects of the joining teammate can be copied in; same-name projects merge.
  Anyone else on the network can read every document in a web browser, nothing to install.
- **Library in a shared folder** — *Team › Library in a shared folder*: enter a NAS, file-server or network-drive
  address (`\\NAS\GDD`, `Z:\GDD`) and every teammate works in the library file there together, live, with no app
  that must stay open. If the folder has no library yet, GDD Studio offers to move yours there; Windows asks for the
  share's password once and remembers it. Cloud-synced folders (OneDrive, Dropbox, Google Drive) get a warning: they
  are not shared live. *Settings › Move the library / Open a library* do the same for any folder.
- **Updates** — checks [latest.json](https://sunlayggx.github.io/gdd-studio/latest.json) at startup (can be turned off
  in *Settings*) and installs a new version in one click: the installer is downloaded from this repository's releases
  only, its SHA-256 checked, then it upgrades in place and reopens the app.

Download page: <https://sunlayggx.github.io/gdd-studio/>

## Using it

| Where | What |
|---|---|
| Install | Run `GDDStudio-Setup-x64.msi`: license, install folder, features (Start menu, desktop shortcut, firewall rule for sharing), install. |
| Data | `%LocalAppData%\GDD Studio\library.db` — one file, back it up (*Settings* shows where it is). Uninstalling keeps it. Preferences: `settings.json` next to it. |
| Team | *Team* page → tick *Share this library*, *Copy* the invitation (`gdd://<computer>,<addresses>:8470/<code>/<pin>`) and send it. Teammates paste it in *Join a teammate's library*. Browsers read at `https://<this-computer>:8470/`. |
| Uninstall | *Settings › Apps*, or *Uninstall GDD Studio* in the Start menu. The same MSI also offers Change and Repair. |

Sharing is off by default. When on, anyone on the local network who can reach the computer can read every document
in a browser (there is no login); writing needs the team code of the invitation, which *New invitation* replaces
(teammates who had the old one are cut off). All traffic is HTTPS with a certificate GDD Studio makes on first share
and keeps (`team-certificate.pfx` next to the settings). The invitation carries its SHA-256 pin: teammates' apps accept
only that certificate, so nobody on the network can read or alter the traffic or pose as the host. Browsers cannot
check a self-made certificate and warn once (*Advanced › Continue*). The installer's firewall rule covers private and
domain networks only; on a network Windows classes as public, Windows asks before letting other computers connect.

A shared library *file* (NAS, file server, network drive) uses SQLite's classic journal, as SQLite cannot use WAL over a network;
locks and the change counter live in the file, so every app that opens it sees the others' changes.

## Building

Requirements: Windows, .NET 10 SDK. WiX and every other dependency come from NuGet.

```powershell
.\build.ps1 -Version 1.2.0     # tests, self-contained publish, MSI → artifacts\GDDStudio-Setup-x64.msi
dotnet run --project src\GddStudio      # run from source
dotnet test GddStudio.sln               # unit tests
python tools\make-art.py                # regenerate icon, installer bitmaps and web assets (needs Pillow)
```

## Layout

```
src/GddStudio/
  Knowledge/Knowledge.cs     pipeline stages, templates with their examples and tips, fact sheet (the domain knowledge)
  Knowledge/Guide.cs         the beginner's guide chapters and glossary
  Services/ILibrary.cs       what the app works on: a library file or a teammate's library; project copy/merge
  Services/Library.cs        SQLite library (projects and their fact sheets, documents, edit locks, change counter)
  Services/RemoteLibrary.cs  a teammate's library through their app's team API; invitations
  Services/Settings.cs       this computer's preferences (settings.json)
  Services/Updater.cs        update check (docs/latest.json) and in-place MSI upgrade
  Services/DocFormat.cs      FlowDocument storage (files as paths), template → document, document → HTML, moodboards
  Services/MediaFiles.cs     the library folder's Pictures/Videos/Audio/Models/Files: paths, safe resolution, storing
  Services/Media.cs          files in documents: adding, showing (lighter copy, upright), cards, older documents
  Services/ShareServer.cs    Kestrel (HTTPS) on the LAN: read-only web viewer, and the team API (needs the team code)
  Services/TeamCertificate.cs  the self-made HTTPS certificate and its pin
  Services/NetworkShare.cs   shared folders: sign-in prompt, mapped drive → \\server\share, cloud-folder check
  Services/WebPages.cs       its HTML pages (also used by "Export as HTML")
  ViewModels/                navigation, lists, pipeline progress, sharing
  Views/                     pipeline, documents, templates, guide, sharing, settings, editor, dialogs, tag box
tests/GddStudio.Tests/       storage, HTML rendering, escaping, catalog and guide checks, library files, locks, team API, merging
installer/                   WiX 6 MSI: Package.wxs, SetupUI.wxs (wizard), license and bitmaps
```

## Notes

- The installer is not code-signed: Windows SmartScreen shows *More info › Run anyway* until it is.
- Keep `UpgradeCode` in `installer/Package.wxs` unchanged and raise `-Version` for each release: new versions then
  replace old ones in place.
