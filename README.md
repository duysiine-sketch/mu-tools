# MU Tools v1.0.4 — based on v1.0.3

This source update preserves the v1.0.3 tool and adds Hỏa Diệm commands `//mg2` through `//mg50`.

While the MU game window is focused, type a command such as `//mg2`, `//mg17`, or `//mg50`, then press Enter. The tool validates the expected bytes at `Main.exe+1AE859` before applying the hook. Use `//1` to disable the active patch and restore the original bytes.

Existing v1.0.3 commands and features are retained.

## Build
Requires Windows and the .NET 8 SDK. From `MU_ModeTool`, run `build.bat`.
