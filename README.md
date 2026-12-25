# Quantum Bot SDK for Godot

A port of Photon's **Quantum Bot SDK 3.10.6** (HFSM, behaviour trees and utility theory) from Unity to Godot 4.8 (.NET) with
the Quantum Godot addon 3.1.1. Work in progress: the simulation runs, the visual editor does not exist yet. The plan is in
`BOT_SDK_PORT_PLAN.md`.

| Folder | Content |
|---|---|
| `QuantumUser/Simulation/BotSDK/` | The Bot SDK's simulation, as Photon ships it. Changed lines have a `Quantum Godot:` comment. |
| `addons/quantum_bot_sdk/` | The Godot part. So far `BotSDKDebugger`, which marks a bot's view for the debugger. |
| `Collectors/`, `QuantumUser/Simulation/Collectors/` | The Collectors sample: bots carry jewels to a box. |
| `QuantumUser/Resources/DB/CircuitExport/` | The sample's AI, compiled by Unity's editor and converted to `.tres`. |
| `tools/unity2godot/` | The converter for those files. |

## Build and play

1. Once per machine, from this folder, seed NuGet's package cache from the Godot download:
   `dotnet restore addons/quantum/Build/GodotPackages.csproj --source "<Godot folder>/GodotSharp/Tools/nupkgs"`
2. Open the folder in the Godot 4.8 .NET editor, build, and run the project (F5). Move with W, A, S, D or the arrow keys.

Tests: `cd Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests && dotnet run`

Quantum and the Bot SDK belong to Exit Games; their terms apply to that code.
