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
- **Writing help** — the editor counts the sections still to write and jumps to the next one (F11); typing in a
  placeholder replaces it. Documents save themselves; approving one with unwritten sections asks first.
- **Built-in word processor** — headings, fonts, colours, highlight, lists, indentation, alignment, tables, pictures,
  spell check, undo/redo. Export to RTF (opens in Word), HTML, or print / PDF.
- **One central library** — every project and document lives in one SQLite database with stage, status
  (Draft / In review / Approved / Obsolete), author, search and filters.
- **Team sharing** — the computer holding the library can serve it read-only on the local network; collaborators open
  it in any web browser, nothing to install.
- **Updates** — checks [latest.json](https://sunlayggx.github.io/gdd-studio/latest.json) at startup (can be turned off
  in *Settings*) and installs a new version in one click: the installer is downloaded from this repository's releases
  only, its SHA-256 checked, then it upgrades in place and reopens the app.

Download page: <https://sunlayggx.github.io/gdd-studio/>

## Using it

| Where | What |
|---|---|
| Install | Run `GDDStudio-Setup-x64.msi`: license, install folder, features (Start menu, desktop shortcut, firewall rule for sharing), install. |
| Data | `%LocalAppData%\GDD Studio\library.db` — one file, back it up. Uninstalling keeps it. |
| Sharing | *Team sharing* page → tick *Share the library on the local network*. Collaborators open `http://<this-computer>:8470/`. |
| Uninstall | *Settings › Apps*, or *Uninstall GDD Studio* in the Start menu. The same MSI also offers Change and Repair. |

Sharing is off by default. When on, anyone on the local network who can reach the computer can read every document
(there is no login); nothing can be modified from the browser. The installer's firewall rule covers private and domain
networks only; on a network Windows classes as public, Windows asks before letting other computers connect.

## Building

Requirements: Windows, .NET 10 SDK. WiX and every other dependency come from NuGet.

```powershell
.\build.ps1 -Version 1.1.0     # tests, self-contained publish, MSI → artifacts\GDDStudio-Setup-x64.msi
dotnet run --project src\GddStudio      # run from source
dotnet test GddStudio.sln               # unit tests
python tools\make-art.py                # regenerate icon, installer bitmaps and web assets (needs Pillow)
```

## Layout

```
src/GddStudio/
  Knowledge/Knowledge.cs     pipeline stages and templates (the domain knowledge)
  Services/Library.cs        SQLite library (projects and their fact sheets, documents, settings)
  Services/Updater.cs        update check (docs/latest.json) and in-place MSI upgrade
  Services/DocFormat.cs      FlowDocument storage, template → document, document → HTML
  Services/ShareServer.cs    read-only Kestrel web viewer for the LAN
  Services/WebPages.cs       its HTML pages (also used by "Export as HTML")
  ViewModels/                navigation, lists, pipeline progress, sharing
  Views/                     pipeline, documents, templates, sharing, settings, editor, dialogs, tag box
tests/GddStudio.Tests/       storage, HTML rendering, escaping, catalog checks
installer/                   WiX 6 MSI: Package.wxs, SetupUI.wxs (wizard), license and bitmaps
```

## Notes

- The installer is not code-signed: Windows SmartScreen shows *More info › Run anyway* until it is.
- Keep `UpgradeCode` in `installer/Package.wxs` unchanged and raise `-Version` for each release: new versions then
  replace old ones in place.
