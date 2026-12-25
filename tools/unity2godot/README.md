# unity2godot

Converts the compiled Collectors AI of Photon's Unity Bot SDK sample, and its `SystemsConfig`, to `.tres` files with the
same GUIDs. It is a stopgap until the visual editor compiles the documents itself, and the source of the reference data for
that compiler.

```
dotnet run -- <Unity sample>/Assets [<Godot project folder>]
```

- One `.asset` holds many Quantum assets. The main one becomes `<name>.tres`, the others `<name>/<asset name>.tres`.
- Values are written by C# type. An unknown field or class is an error; the exit code is 0 when there was none.
- Existing files are overwritten.
