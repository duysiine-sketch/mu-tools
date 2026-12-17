# duyduy1 / MU mode switcher - Supabase License

## License behavior
- On first launch, the tool asks for a license key.
- The key and a generated device ID are saved under `%APPDATA%\\duyduy1\\`.
- The tool calls the Supabase Edge Function `license-manager` with `activate` at startup.
- While running, it calls `check` every 10 seconds. If the server says the key is invalid/revoked, the active mode is disabled and the tool exits.
- The client contains only the Supabase publishable key. It does NOT contain the service-role key or `ADMIN_SECRET`.
- Internet is required for activation and periodic checks. A failed server request is treated as invalid and closes the tool.

## Hidden/background behavior
- The main window is hidden and does not appear on the taskbar or system tray.
- The process remains visible in Task Manager.
- License activation and server checks remain enabled.

## Existing commands preserved
- `//2` -> x2 dl
- `//3` -> x3
- `//4` -> x4
- `//12` -> 1 2
- `//24` -> 2 4
- `//9` -> vip 1
- `//1` -> disable all active hooks and restore original bytes
- `//0` -> disable all active hooks, restore original bytes, and exit

The six modes, hook RVA and command handling are retained from the uploaded source.

## Build
Requires Windows 10/11 and .NET 8 SDK. Extract the ZIP, open CMD in `MU_ModeTool`, run `build.bat`.
Published EXE: `bin\\Release\\net8.0-windows\\win-x86\\publish\\Cốc Cốc.exe`.

## Important
This archive contains updated source code, not a newly compiled EXE. Build it on Windows with the .NET 8 SDK, then test using a valid license key. The server-side Edge Function must be deployed as `license-manager`, with JWT verification disabled as configured earlier. Never put `service_role` or `ADMIN_SECRET` into this client application.


## Combined command //dw1
- Hook `Main.exe+1B5276`: 4 normal calls, then one Delay call; the counter resets immediately after Delay so the cycle repeats exactly.
- Hook `Main.exe+19D1E7`: one normal call, then an X2 burst (two calls), repeating.
- Both hooks are enabled as one session. If either hook fails validation, the already-enabled hook is rolled back.
- `//1`, `//0`, and closing the tool restore both hooks.


## Automatic updates

The app checks the latest GitHub Release at startup. Publish `MU-Tools-win-x86.zip` as a release asset and use a version tag such as `v1.0.1`. See `AUTO_UPDATE_SETUP.txt`.


## Hỏa Diệm commands

While the game window is focused, type `//mg2` through `//mg50` and press Enter. The selected command repeats the Hỏa Diệm call the specified number of times. Type `//1` to disable the active patch. The hook is guarded by the expected bytes at `Main.exe+1AE859`; if the game build differs, the command is rejected instead of patching an unknown location.
