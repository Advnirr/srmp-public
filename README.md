# SRMP Revival: co-op fixes for Slime Rancher 1

This fork of [cachenetworks/srmp-public](https://github.com/cachenetworks/srmp-public) contains the **mp5** fixes for the SRML build. SRMP was originally created by SatyPardus.

- The host reserves an item before a client can vacuum it into inventory. Failed pickups release the reservation.
- Repeated Host clicks and late EOS callbacks no longer start a second server on the same player.
- Packet fragments are tracked per peer. The host skips sending packets to itself and clears peer state on disconnect.

## Using this fork

1. Back up your world before testing. These changes do not repair existing duplicates or recover missing slimes.
2. Install SRML for the Windows version of Slime Rancher 1 (including Steam Proton). Launch once and close the game.
3. [Build the SRML configuration](#building) from this branch. Copy `Builds/SRMP/SRMP.dll` to `SRML/Mods/SRMP.dll` next to the game executable. Move any old `SRML/Libs/SRMP.dll` outside the game folder.
4. Use the same build on both machines. The menu shows **v1634** for both mp4 and mp5; only mp5 includes the duplicate host fix. Builds using protocol 1630 are incompatible.
5. Load a world and click **Host**. Share the server code privately. The other player can enter it under **Join** in the main menu.

Tested startup under Proton. Pickup contention and repeated lobby callbacks were tested with simulated peers. A full two-player regression run is still pending.

## Upstream release installer

The steps below are for packaged upstream releases, not for building this fork.

1. Install SRML for Slime Rancher 1 and launch the game once.
2. Close Slime Rancher.
3. Download an SRMP Revival release package.
4. Double-click `Install SRMP.cmd`.

The installer detects common Steam/Epic locations, validates the game folder and `SRML/Mods`, refuses to modify files while the game is running, backs up an existing SRMP build, SHA-256 verifies the replacement, and records enough information for `Uninstall SRMP.cmd` to restore the previous build.

For a custom game path:

```bat
"Install SRMP.cmd" -GamePath "D:\Games\Slime Rancher"
```

See [README_REVIVAL.md](README_REVIVAL.md) for release/build details.

## Revival reliability work

The current revival branch includes targeted fixes for several failure modes found during the source audit:

- multiplayer chat Return-key focus/reopen race fixed;
- null/blank remote chat entries are no longer rendered;
- chat rendering no longer leaks faded GUI alpha into other windows;
- long unbroken chat text can no longer overflow the old fixed wrapper buffer;
- plort collectors use host authority while region ownership is still initializing;
- non-authoritative collectors no longer emit `StartCollection` synchronization;
- the global packet-handling suppression flag is forcibly cleared on every client/server handler exit, including custom-packet early returns and exceptions.

The historical bug list is tracked in [BUG_STATUS.md](BUG_STATUS.md). Timing-sensitive multiplayer defects are not called verified until they pass the real two-client matrix in [TESTING.md](TESTING.md).

## Building

Open `SRMP.sln` in Visual Studio 2022 or Rider and build the **SRML** configuration. The project still depends on Slime Rancher/SRML assemblies, so point the project Reference Paths at your Slime Rancher managed assemblies as needed.

The T4 tool used by the project is:

```text
dotnet tool install -g dotnet-t4
```

After building, create a distributable Windows package from the real DLL:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 `
  -SrmpDll "C:\path\to\SRMP.dll" `
  -Version "2026.09.13"
```

The packager creates the installer ZIP and a SHA-256 checksum; it does not substitute an unrelated or untested binary.

## Manual / compatibility information

The original user manual and historical compatibility notes remain available in [manual.md](manual.md). Some troubleshooting workarounds in that document describe older builds, so use the revival bug status for current verification.

## Credits

SRMP was originally created by **SatyPardus** and later received maintenance and fixes from community contributors including Twirlbug and others in the repository history. The revival intentionally preserves that history and credit.
