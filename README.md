# MU-Tools

Source for the MU game helper tool. The app checks the latest GitHub Release at startup and can download, replace, and relaunch itself.

## Automatic updates

- Repository: https://github.com/duysiine-sketch/mu-tools
- The updater checks the latest release on startup.
- A release must include the asset `MU-Tools-win-x86.zip`.
- The included GitHub Actions workflow builds that asset automatically when a tag beginning with `v` is pushed (for example `v1.0.1`).
- Create a GitHub Release using a new `vX.Y.Z` tag; Actions builds the Windows x86 package and attaches it to that release.

See `tools key update/device_name_update/MU_ModeTool/AUTO_UPDATE_SETUP.txt` for details.
