# ThixShot

- Commit author and committer are Matthias Schmoldt. Use his configured Git identity. Keep commit attribution exclusive to him.
- Work on `dev` for nightlies and `main` for releases. When advancing both from the same commit, fast-forward the branches. The version number comes from the GitHub workflow run number.
- Follow the ThixClip desktop design. Use the shared MatDesktop window, title bar, navigation, typography, color tokens, control themes and light/dark support. Keep the files copied from MatDesign unchanged and make application-specific changes outside the toolkit.
- Keep business operations in static classes and enforce permissions there. Keep file and server access out of the presentation model.
- "Anwendung ins Tray minimieren" (`AppSettings.MinimizeToTray`, `TrayBehavior`, key `minimizeToTray` of `src/ThixShot/installer.json`): closing the studio goes through `StudioWindow.CloseToTrayOrExit` (on: hidden into the tray, out of the Dock; off: `ExitRequested`); `App` owns the tray (`Tray/TrayIcon`), the single instance and the end (`ExitApplication`). A test ends its studio with `StudioTests.End`.
- `installer.json` is the SETUP-08 contract with ThixLauncher (`--configure` with `--autostart`, `--automatic-updates`, `--minimize-to-tray`; a wrong value exits with code 2): keep `InstallerOptions`, the manifest step of the workflow and `TrayTests` in step with it.
- Tray standard (decided 13.12.2026): tray on, autostart on. ThixLauncher passes no options to the Windows MSI, so the defaults of `installer.json` apply there; no launcher change planned. A missing value in settings.json means the default (no migration).
