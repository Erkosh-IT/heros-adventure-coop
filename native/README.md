# Early save-path helper

This prototype has passed mock-engine checks. Deployment and a real game launch remain pending identification of the official test build and verification of save isolation.

The inspected executable imports UnityPlayer.dll!UnityMain. A proxy with that export can load a renamed engine DLL and patch ordinary imports before calling UnityMain. The original installation must never be altered. Any later deployment would need a verified backup and file-hash checks in a workspace copy.

## Default closed gate

Default builds always return exit code 86 without loading the engine. An explicitly reviewed/tested build must define COOP_ISOLATION_ALLOW_EXECUTION=1, and the adjacent `coop-isolation.allow` file must contain exactly these ASCII bytes, including CRLF after both lines:

```
COOP_ISOLATION_REVIEWED_V1\r\nprofile=coop-profile\r\n
```

The fixed profile root is `coop-profile` adjacent to the proxy. The gate does not establish that this directory is inside the workspace; deployment review must verify the resolved location and every ancestor, including reparse points. The prototype checks reparse points only at profile directories it creates or reuses. It does not prevent races.

After the gate passes, the process-only HERO_COOP_ISOLATION_ROOT environment variable is set to this profile root for the managed diagnostic probe's assertions. LocalLow retains the game's DefaultCompany/Wulin suffix, allowing the observed WulinBackup sibling derivation to remain beneath the profile root. This path construction is not enforcement against arbitrary writes.

## Behavior implemented in source

- Redirect SHGetFolderPathW for Profile, AppData, LocalAppData, and Documents.
- Redirect SHGetKnownFolderPath for Profile, RoamingAppData, LocalAppData, LocalAppDataLow, and Documents; returned memory uses CoTaskMemAlloc.
- Unknown folder IDs are forwarded unchanged. Their outputs are not isolated.
- Deny RegCreateKeyExW, RegCreateKeyW, RegSetValueExW, and RegSetValueExA from patched ordinary imports/dynamic GetProcAddress calls. No global registry settings are modified.
- Wrap LoadLibraryExW and LoadLibraryW to patch returned executable modules, including GameAssembly when loaded through those wrapped paths.
- Wrap GetProcAddress name lookups for those APIs; ordinals are forwarded.
- Refuse malformed or unsupported ordinary import tables instead of guessing. Patch failures after a wrapped dynamic load terminate the process with code 86.

## Material gaps; first launch remains blocked

1. The real engine and its dependencies execute DllMain before their IATs are patched. Earlier loader activity is outside this guard.
2. Dependency modules are not recursively patched. Modules loaded before wrappers, ANSI/native loader APIs, direct system calls, delay imports, ordinal imports, GetProcAddress obtained elsewhere, and internal OS calls can bypass hooks.
3. No CreateFile/NtCreateFile, delete, move, directory, memory-map, shell, crash reporter, or child-process enforcement exists. Hardcoded paths, traversal, symlink changes, environment paths, and backup/migration paths may escape.
4. Registry deletion/rename, transacted APIs, ANSI create APIs, RegSetKeyValue and native registry calls are not covered. Registry reads are not isolated. Denying key creation may stop normal game startup; handle that by failing, never by silently permitting writes.
5. No network or Steam/cloud/account isolation exists.
6. Renaming UnityPlayer may affect self-lookup or plugin expectations. No ABI or behavioral compatibility has been tested.
7. IAT patching is not a memory-safe parser for hostile modules, and the small PE bounds checks do not constitute a security boundary.

SaveManager/ES3 hooks and/or a genuinely enforced process sandbox plus write monitoring are still needed. The presence of this source must not be described as safe isolation.

## Fixture build and checks

Portable Zig 0.17.1 was approved and verified against the publisher hash recorded in `../../native-tool-plan.md`.

From this directory, after approval, build a disabled-gate artifact into a separate `build/` folder:

```
zig cc -target x86_64-windows-gnu -shared -O2 -Wall -Wextra isolation_proxy.c UnityPlayer.def -o build/UnityPlayer.dll -lole32 -lshell32 -ladvapi32 -luuid
```

The `tests/run.ps1` fixture builds both configurations in a fresh directory and runs only the mock host and mock engine. Its opt-in binary is for the fixture. Verify exports and architecture before any deployment.

## Required synthetic tests before any real engine

- Fake UnityMain engine writes only to test fixture files and logs queried paths.
- Default gate and missing/malformed marker never load the fake engine.
- Exact gate gives the expected workspace paths, including LocalLow and allocated known-folder return values.
- Fake engine direct imports and dynamic GetProcAddress calls receive the same redirects.
- All four registry wrappers deny writes and clear output handles/dispositions.
- Fake GameAssembly loaded through both wrapped Unicode loader APIs receives hooks.
- Record that fake-engine DllMain runs before patching; the test must demonstrate this gap, not hide it.
- Exercise unsupported import-table failure and unknown-folder passthrough.

Ran `tests/run.ps1` successfully. Four checks passed: default build refuses a valid marker; opt-in build refuses a missing marker and a malformed marker; mock engine observes both folder path redirections, the equivalent dynamic folder query, and the denied `RegSetValueExW` call. The compiler emitted warnings for the function-pointer casts to `FARPROC`. The rest of the scenarios above, actual filesystem isolation, and Windows/Mac gameplay remain untested.
