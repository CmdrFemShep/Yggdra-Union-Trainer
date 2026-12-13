# Yggdra Union Trainer 1.3.0

A Windows trainer for the supported Steam English x64 build of **Yggdra Union: We'll Never Fight Alone**, with combat controls, reusable cards, morale protection, and an Oasis scene replay button.

> **Instant kill can sometimes break or stall the game.** The **One-hit normal attacks** switch is the instant-kill option. It affects verified normal attacks only; it does not cover every skill or opening sequence. If a battle stalls, switch it off. If play does not resume, reload an earlier save. Disabling a cheat or detaching cannot undo a game state that has already stalled.

Back up your saves before using the trainer and keep a separate save from before the battle or mission you are testing. The trainer does not create save backups for you.

## Download and start

1. Download and extract `Yggdra-Union-Trainer-v1.3.0.zip` from this repository's Releases page.
2. Start the supported game yourself and load your save.
3. Detach and close any older trainer before attaching this one.
4. Open `Yggdra-Union-Master-Trainer.exe` and click **Attach to game**.
5. Enable the options you want. All four switches start **OFF**; attaching alone does not change game memory.

The EXE can stay outside the game folder. There is no installer, Python dependency, Cheat Engine dependency, or internet requirement. Windows x64 and the .NET Framework 4.x runtime are required; enable or install that Windows runtime only if it is missing. Run the trainer at the same privilege level as the game.

## Controls

| Control | Effect and limits |
| --- | --- |
| **Invincible allies** | Protects living allied squads through the supported combat damage and direct-loss paths. It does not revive defeated units or prevent every scripted removal or mission-loss condition. |
| **One-hit normal attacks** | Makes supported ordinary attacks lethal when native immunity and survival rules allow. Special skills and opening sequences keep their native enemy-damage behavior. See the stall warning above. |
| **Protect allied morale** | Prevents allied morale reductions through the supported ordinary, scripted, and special-combat paths. It does not revive a unit whose morale is already zero. |
| **Reusable cards** | Keeps cards selected while this option is enabled available for later turns. It does not restore cards already spent. |
| **Replay Oasis scene** | Replays the already-unlocked Oasis scene on Battlefield 29 under the conditions below. |
| **All switches off** | Disables the four ongoing cheat options. It does not cancel dialogue or a replay already in progress. |
| **Detach** | Removes the trainer's active hooks. Finish an Oasis replay before detaching or closing the trainer. |

Options reset when you detach or restart the game. Reattach and enable them again for a new session.

## Oasis replay and artwork testing

The replay feature began as an artwork-testing aid for [Yggdra Union Oasis CG Mod](https://github.com/CmdrFemShep/Yggdra-Union-Oasis-CG-Mod). The natural mission trigger can be difficult to reach and repeat, so the button makes it easier to check replacement artwork after the scene has been unlocked.

This is a **replay tool, not a first-time unlock tool**. It requires:

- Battlefield 29, in one of its supported map states.
- The Oasis CG already unlocked in the gallery.
- Your own turn on the ordinary tactical map, with no selection, movement, menu, battle, or dialogue in progress.
- Yggdra alive and available on that map.

Click **Replay Oasis scene**, return to the game, and advance the dialogue normally. The trainer shows a reason if replay is unavailable. Noon, the discovery tile, town discovery, and possession of the Mint are not required for an already-unlocked replay.

Replay uses the currently loaded scene and artwork. It does not consume the Mint, grant the Fairy Bell or other items, reveal the town, advance the mission, or unlock the CG for the first time. Temporary event state, unit visibility, and remaining movement are restored when playback finishes. Finish the entire scene before detaching or closing the trainer. After changing artwork, reload or restart the game yourself so it loads the updated assets.

Version 1.3 recognizes the corrected dialogue-cue script produced by **Oasis CG Patcher 2.2**: portrait 72 at Yggdra's "!?", followed by portrait 73 at "Aiieeeeeee!". The Mint dialogue keeps its original timing; the fairy and background CG keep their existing routing. All three previously supported scripts, including the Patcher 2.1 script, remain compatible. Trainer controls and replay requirements are unchanged.

## Compatibility and saves

Only the supported **Steam English x64 executable build**, either unmodified or with the supported [Oasis CG Mod](https://github.com/CmdrFemShep/Yggdra-Union-Oasis-CG-Mod), is accepted. Other game versions, ports, executable modifications, and conflicting trainers are not supported. The trainer checks the executable and relevant code before enabling changes.

The trainer modifies the running game's memory. It does not directly edit game executables, artwork, or save files. The game can still save progress affected by enabled options, which is why a separate save backup matters. Detaching restores the original code; a small inactive allocation remains until the game exits so native return addresses stay valid.

## Version 1.3 validation

Pure code tests passed for all four supported script variants, including the corrected Patcher 2.2 cues. This update has not been tested in the live game. The portable ZIP includes the compatibility report in `Validation`.

Apply the artwork with Patcher 2.2 while the game is closed, then restart the game yourself so it loads the updated assets. Use the replay button only after its requirements above are met.

## Build from source

The repository root contains the production C# files, `app.manifest`, and `build.ps1`. The separate source ZIP contains these same build inputs. On Windows with the .NET Framework x64 compiler available, run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The build creates `Yggdra-Union-Master-Trainer.exe` in the same folder. It does not download dependencies or access the game.

Release checksums are listed in `SHA256SUMS.txt`. To check a downloaded executable or ZIP in PowerShell, use `Get-FileHash -Algorithm SHA256` and compare its result with that file.
