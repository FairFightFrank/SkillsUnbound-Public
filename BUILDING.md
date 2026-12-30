# Building and testing Skills Unbound 0.1.3

Use PowerShell 7.6 and the .NET 8 SDK on Windows. Install Barotrauma and LuaCsForBarotrauma in one Steam library. Set `BAROTRAUMA_STEAMAPPS` to the library's `steamapps` folder. The published build used Barotrauma 1.15.41.0, LuaCs 1.0.125 and SDK 8.0.428.

## Build the client and dedicated server

From the checkout root, run the following commands.

```powershell
pwsh -NoProfile -File tools/build.ps1 -WithTests
pwsh -NoProfile -File tools/package.ps1
```

For compilation alone, omit `-WithTests`. The test suite creates character and item fixtures, uses the native skill gain and job XML methods, and transfers synchronization data between test processes. Home & Harbor workstation formula checks run when the DLC is installed. These tests do not join an online game.

The compiler writes the two plugin DLLs under `bin`. Test output stays under `.work`. The package command checks the seven runtime files and creates `dist/SkillsUnbound-0.1.3.zip` along with the two LocalMods layouts. Use one copy at a time. Keep local settings outside the package. The example configuration shows the defaults.

## Optional compatibility checks

Build [Quality Unbound](https://github.com/FairFightFrank/QualityUnbound-Public) 0.2.30 from source with its `tools/build.ps1 -Package` command. With the two public checkouts side by side, run the following from the Skills Unbound root.

```powershell
pwsh -NoProfile -File tools/build.ps1 -WithTests -QualityRoot ../QualityUnbound-Public
```

This also exercises both plugin load orders. The [joint test instructions](https://github.com/FairFightFrank/QualityUnbound-Public/blob/main/BUILDING.md) cover additional fractional XP and outpost inventory tests. Quality Unbound is optional for normal gameplay.
