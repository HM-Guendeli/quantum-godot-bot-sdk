# unity2godot

Converts the AI assets that Unity's editor compiled in Photon's Bot SDK sample to `.tres` files with the same GUIDs. The tests
compare the output of our document compiler with them (`Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Documents/Unity`). It
also converts the `SystemsConfig` of both samples and the character controllers of the Spellcaster's enemies, which go to
`Collectors/Assets` and `Spellcaster/Assets`.

```
dotnet run -- <Unity sample>/Assets [<Godot project folder>]
```

- One `.asset` holds many Quantum assets. The main one becomes `<name>.tres`, the others `<name>/<asset name>.tres`.
- Values are written by C# type. An unknown field or class is an error; the exit code is 0 when there was none.
- Existing files are overwritten.
