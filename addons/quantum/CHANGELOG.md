# 3.1.1

## Preview

### Dec 18, 2026

**What's New**

- The first release of Quantum Godot with its own version: a Godot 4.7.2 .NET addon, `addons/quantum/`, that runs the Photon Quantum 3.1 C# simulation as it ships. The developer guide (`guide/README.md` of the release) describes every part and lists the limits of this preview
- The version is in `addons/quantum/plugin.cfg` (Project Settings > Plugins) and in the names of the release zips. A later addon fix raises the patch number, 3.1.2, whatever the Quantum version

**Changes**

- Built on Quantum 3.1.1 Stable 2333; what changed in Quantum is in `addons/quantum/Sdk/CHANGELOG.md`. Its code generator, CodeGen version 46, changes the generated `Globals`: a game made with an earlier addon gets new `QuantumUser/Simulation/Generated/` files at its next editor load or `--quantum-codegen` run. Commit them with the upgrade
- Code after `await QuantumRunner.StartGameAsync` sees `State == SessionState.Running`, and adding players or shutting the runner down there is safe

**Bug Fixes**

- Fixed: An issue where the online start sent the secret client id to every client in the room as the Photon `UserId`. `QuantumOnline.ConnectAndStartAsync` sends `QuantumOnline.GetUserId(clientId)`, a hash the client id cannot be read back from, so a player's Photon `UserId` differs from earlier versions. A game with its own matchmaking sets `MatchmakingArguments.UserId` the same way
